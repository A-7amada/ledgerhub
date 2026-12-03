using System.Globalization;
using LedgerHub.Application;
using LedgerHub.Infrastructure;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Web;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;

using System.Threading.RateLimiting;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.Cookies;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddLocalization(o => o.ResourcesPath = "Resources");
builder.Services.AddControllersWithViews()
    .AddViewLocalization()
    .AddDataAnnotationsLocalization();
builder.Services.Configure<RequestLocalizationOptions>(o =>
{
    var cultures = new[] { new CultureInfo("en"), new CultureInfo("ar") };
    o.DefaultRequestCulture = new RequestCulture("en");
    o.SupportedCultures = cultures;
    o.SupportedUICultures = cultures;
    o.RequestCultureProviders = new IRequestCultureProvider[] { new CookieRequestCultureProvider() };
});

var cs = builder.Configuration.GetConnectionString("Default")
         ?? Environment.GetEnvironmentVariable("LEDGERHUB_DB")
         ?? "Host=localhost;Port=5433;Username=postgres;Database=ledgerhub_dev";
if (Environment.GetEnvironmentVariable("LEDGERHUB_DB_HOST") is { Length: > 0 } dbHost)
{
    // Deploy setup: the password is its own secret variable, the rest is not secret.
    cs = new Npgsql.NpgsqlConnectionStringBuilder
    {
        Host = dbHost,
        Username = Environment.GetEnvironmentVariable("LEDGERHUB_DB_USER") ?? "postgres",
        Password = Environment.GetEnvironmentVariable("LEDGERHUB_DB_PASSWORD"),
        Database = Environment.GetEnvironmentVariable("LEDGERHUB_DB_NAME") ?? "postgres",
        SslMode = Npgsql.SslMode.Require
    }.ConnectionString;
}
cs = LedgerHub.Infrastructure.ConnectionStrings.Normalize(cs);
builder.Services.AddInfrastructure(cs);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantContext, ClaimsTenantContext>();
builder.Services.AddLedgerHubServices();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.HttpOnly = true;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
    });
// LH-011 AC3: login rate limit per client IP. Defaults are configuration, not logic.
var loginLimit = builder.Configuration.GetValue("RateLimit:LoginPerMinute", 10);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = loginLimit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

if (Environment.GetEnvironmentVariable("LEDGERHUB_MIGRATE") == "1")
{
    using var scope = app.Services.CreateScope();
    using var mdb = scope.ServiceProvider.GetRequiredService<TenantDbFactory>().Create(null, asAppRole: false);
    mdb.Database.Migrate();
}

// Optional staging seed: creates one demo company once (no-op if it exists). Password comes from a secret env var.
if (Environment.GetEnvironmentVariable("LEDGERHUB_SEED_COMPANY") is { Length: > 0 } seedCo
    && Environment.GetEnvironmentVariable("LEDGERHUB_SEED_PASSWORD") is { Length: > 0 } seedPw)
{
    using var scope = app.Services.CreateScope();
    var f = scope.ServiceProvider.GetRequiredService<TenantDbFactory>();
    using var plat = f.Create(null, asAppRole: false);
    if (!plat.Tenants.Any(t => t.ShortName == seedCo.ToLower()))
        await scope.ServiceProvider.GetRequiredService<PlatformService>()
            .CreateCompanyAsync("Demo company", seedCo, "demo@ledgerhub.invalid", seedPw);
    else
        await scope.ServiceProvider.GetRequiredService<PlatformService>()
            .UpgradeCompanyAsync(plat.Tenants.First(t => t.ShortName == seedCo.ToLower()).Id);
}

app.UseStaticFiles();
app.UseRequestLocalization();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", async (AppDbContext db) =>
    Results.Ok(new { status = "ok", db = await db.Database.CanConnectAsync() }));
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");

app.Run();

public partial class Program { }
