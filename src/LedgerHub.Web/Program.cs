using System.Globalization;
using LedgerHub.Application;
using LedgerHub.Infrastructure;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Web;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;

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
builder.Services.AddInfrastructure(cs);
builder.Services.AddScoped<ITenantContext, NullTenantContext>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

if (Environment.GetEnvironmentVariable("LEDGERHUB_MIGRATE") == "1")
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
}

app.UseStaticFiles();
app.UseRequestLocalization();
app.UseRouting();
app.UseAuthorization();

app.MapGet("/health", async (AppDbContext db) =>
    Results.Ok(new { status = "ok", db = await db.Database.CanConnectAsync() }));
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");

app.Run();

public partial class Program { }
