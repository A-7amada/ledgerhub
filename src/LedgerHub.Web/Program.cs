using Microsoft.AspNetCore.DataProtection;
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
builder.Services.AddControllersWithViews(o =>
    {
        o.Filters.Add<LedgerHub.Web.FeatureViewDataFilter>();
        o.Filters.Add<LedgerHub.Web.TenantLifecycleFilter>();
    })
    .AddViewLocalization()
    .AddDataAnnotationsLocalization();
builder.Services.AddScoped<LedgerHub.Web.FeatureViewDataFilter>();
builder.Services.AddScoped<LedgerHub.Web.TenantLifecycleFilter>();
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
// LH-147: keep the data protection key ring in the database, so a restart or an idle spin-down does not
// invalidate every session. The repository creates its own table on first use (platform data, not tenant data).
builder.Services.AddDataProtection()
    .SetApplicationName("LedgerHub")
    .SetDefaultKeyLifetime(TimeSpan.FromDays(90))
    .AddKeyManagementOptions(o => o.XmlRepository = new LedgerHub.Web.Security.SqlKeyRepository(cs));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantContext, ClaimsTenantContext>();
builder.Services.AddLedgerHubServices();
if (Environment.GetEnvironmentVariable("LEDGERHUB_WORKER") != "0" && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LEDGERHUB_DATA_KEY")))
    builder.Services.AddHostedService<JobWorker>();
// LH-148: the nightly backup, off unless the bucket and the encryption key are configured.
if (LedgerHub.Web.BackupWorker.Configured())
    builder.Services.AddHostedService(sp => new LedgerHub.Web.BackupWorker(cs, sp.GetRequiredService<TenantDbFactory>(), sp.GetRequiredService<ILogger<LedgerHub.Web.BackupWorker>>()));
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.HttpOnly = true;
        // LH-146: behind the proxy the request only looks like HTTPS once the forwarded header is trusted,
        // so SameAsRequest now marks the cookie Secure on every real request.
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
    });
// LH-146: Render terminates TLS and forwards plain HTTP with X-Forwarded-Proto, so without this the app
// treats every request as HTTP (no Secure cookie, no HTTPS redirect). The service is only reachable through
// the proxy, so the proxy hop is trusted; the header still only ever upgrades the scheme.
builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
        | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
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

app.UseForwardedHeaders();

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
    await scope.ServiceProvider.GetRequiredService<PlatformService>().EnsureDefaultPlansAsync();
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

// Optional QA seed: a throwaway company with an admin and a viewer, used for live 403/lockout/audit checks. Passwords come from secret env vars.
if (Environment.GetEnvironmentVariable("LEDGERHUB_SEED_QA_COMPANY") is { Length: > 0 } qaCo
    && Environment.GetEnvironmentVariable("LEDGERHUB_SEED_QA_PASSWORD") is { Length: > 0 } qaPw
    && Environment.GetEnvironmentVariable("LEDGERHUB_SEED_QA_VIEWER_PASSWORD") is { Length: > 0 } qaViewerPw)
{
    using var scope = app.Services.CreateScope();
    var f = scope.ServiceProvider.GetRequiredService<TenantDbFactory>();
    using var plat = f.Create(null, asAppRole: false);
    if (!plat.Tenants.Any(t => t.ShortName == qaCo.ToLower()))
    {
        var t = await scope.ServiceProvider.GetRequiredService<PlatformService>()
            .CreateCompanyAsync("QA test company", qaCo, "qa@ledgerhub.invalid", qaPw);
        using var db = f.Create(t.Id, asAppRole: false);
        var viewer = db.Roles.First(r => r.TenantId == t.Id && r.Name == "Viewer");
        db.Users.Add(new LedgerHub.Domain.Identity.AppUser { TenantId = t.Id, UserName = "viewer", Email = "viewer@ledgerhub.invalid", RoleId = viewer.Id, PasswordHash = LedgerHub.Infrastructure.Services.PasswordHasher.Hash(qaViewerPw) });
        await db.SaveChangesAsync();
    }
    else
    {
        // Repair: an earlier version picked the viewer role across tenants.
        var tid = plat.Tenants.First(t => t.ShortName == qaCo.ToLower()).Id;
        await scope.ServiceProvider.GetRequiredService<PlatformService>().UpgradeCompanyAsync(tid);
        using var db = f.Create(tid, asAppRole: false);
        var role = db.Roles.First(r => r.TenantId == tid && r.Name == "Viewer");
        var u = db.Users.FirstOrDefault(x => x.TenantId == tid && x.UserName == "viewer");
        if (u != null && u.RoleId != role.Id) { u.RoleId = role.Id; await db.SaveChangesAsync(); }
    }

    // Optional second admin ("boss") so two-person checks (preparer cannot approve) can run live.
    if (Environment.GetEnvironmentVariable("LEDGERHUB_SEED_QA_APPROVER_PASSWORD") is { Length: > 0 } qaBossPw)
    {
        var tid = plat.Tenants.First(t => t.ShortName == qaCo.ToLower()).Id;
        using var db = f.Create(tid, asAppRole: false);
        if (!db.Users.Any(x => x.TenantId == tid && x.UserName == "boss"))
        {
            var adminRole = db.Roles.First(r => r.TenantId == tid && r.Name == "Admin");
            db.Users.Add(new LedgerHub.Domain.Identity.AppUser { TenantId = tid, UserName = "boss", Email = "boss@ledgerhub.invalid", RoleId = adminRole.Id, PasswordHash = LedgerHub.Infrastructure.Services.PasswordHasher.Hash(qaBossPw) });
            await db.SaveChangesAsync();
        }
    }
}

// LH-081: platform policy (trial length, grace days, retention, console operators) is data, seeded once.
// Operators come from configuration so a fresh deploy can open the console. A database that is not migrated yet is skipped.
{
    using var scope = app.Services.CreateScope();
    var f = scope.ServiceProvider.GetRequiredService<TenantDbFactory>();
    try { await new SubscriptionService(f).EnsureDefaultsAsync(Environment.GetEnvironmentVariable("PLATFORM_OPERATORS")); }
    catch (Exception ex) { app.Logger.LogWarning(ex, "Platform settings not seeded yet."); }
}

// LH-091: the security headers the review promises, on every response including errors and static files.
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Frame-Options"] = "SAMEORIGIN";
    h["X-Content-Type-Options"] = "nosniff";
    h["Referrer-Policy"] = "no-referrer";
    await next();
});

app.UseStaticFiles();
app.UseRequestLocalization();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", async (AppDbContext db) =>
    Results.Ok(new { status = "ok", db = await db.Database.CanConnectAsync(), runtime = Environment.Version.ToString() }));
// ADR-003 integration endpoints. Auth is the per-tenant API key plus HMAC signature, not the cookie.
app.MapPost("/api/v1/pair", async (HttpRequest req, IntegrationService svc) =>
{
    var d = await req.ReadFromJsonAsync<Dictionary<string, string>>();
    try
    {
        var r = await svc.PairAsync(d?.GetValueOrDefault("code") ?? "", d?.GetValueOrDefault("companyId") ?? "");
        return Results.Ok(r);
    }
    catch (LedgerHub.Domain.Master.DomainRuleException ex) { return Results.BadRequest(new { error = ex.Message }); }
}).RequireRateLimiting("login");
app.MapPost("/api/v1/webhooks", async (HttpRequest req, IntegrationService svc) =>
{
    using var sr = new StreamReader(req.Body);
    var body = await sr.ReadToEndAsync();
    var o = await svc.ReceiveAsync(req.Headers["X-LedgerHub-Key-Id"].ToString(), req.Headers["X-LedgerHub-Key"].ToString(),
        req.Headers["X-LedgerHub-Signature"].ToString(), body);
    return o switch
    {
        WebhookOutcome.Accepted => Results.Accepted(),
        WebhookOutcome.Duplicate => Results.Ok(new { duplicate = true }),
        WebhookOutcome.BadPayload => Results.BadRequest(),
        WebhookOutcome.NotEntitled => Results.Json(new { error = "This company plan does not include the PeopleHub integration." }, statusCode: 402),
        _ => Results.Unauthorized(),
    };
}).RequireRateLimiting("login");
app.MapGet("/api/v1/acks", async (HttpRequest req, IntegrationService svc) =>
{
    DateTime? after = null;
    if (DateTime.TryParse(req.Query["after"].ToString(), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var a)) after = a;
    var list = await svc.AcksAsync(req.Headers["X-LedgerHub-Key-Id"].ToString(), req.Headers["X-LedgerHub-Key"].ToString(), after);
    return list == null ? Results.Unauthorized() : Results.Ok(list);
}).RequireRateLimiting("login");
app.MapGet("/api/v1/outbox", async (HttpRequest req, IntegrationService svc) =>
{
    var limit = int.TryParse(req.Query["limit"].ToString(), out var l) ? l : 100;
    var list = await svc.OutboxAsync(req.Headers["X-LedgerHub-Key-Id"].ToString(), req.Headers["X-LedgerHub-Key"].ToString(), req.Query["after"].ToString(), limit);
    return list == null ? Results.Unauthorized() : Results.Ok(list);
}).RequireRateLimiting("login");
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");

app.Run();

public partial class Program { }
