using System.Security.Claims;
using LedgerHub.Application;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace LedgerHub.Web;

public static class Claims
{
    public const string Tenant = "lh_tenant";
}

/// <summary>Tenant and user come from the signed-in cookie, never from request input.</summary>
public class ClaimsTenantContext : ITenantContext
{
    public ClaimsTenantContext(IHttpContextAccessor a)
    {
        var u = a.HttpContext?.User;
        if (u?.Identity?.IsAuthenticated == true)
        {
            if (Guid.TryParse(u.FindFirstValue(Claims.Tenant), out var t)) TenantId = t;
            if (Guid.TryParse(u.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) UserId = id;
        }
    }
    public Guid? TenantId { get; }
    public Guid? UserId { get; }
}

/// <summary>LH-012: 403 and an audit row when the signed-in user's role lacks the permission.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RequirePermissionAttribute : Attribute, IAsyncAuthorizationFilter
{
    private readonly string _permission;
    public RequirePermissionAttribute(string permission) => _permission = permission;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext c)
    {
        var u = c.HttpContext.User;
        if (u.Identity?.IsAuthenticated != true) { c.Result = new UnauthorizedResult(); return; }
        var svc = c.HttpContext.RequestServices.GetRequiredService<PermissionService>();
        var ok = Guid.TryParse(u.FindFirstValue(Claims.Tenant), out var t)
                 && Guid.TryParse(u.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
                 && await svc.CheckAsync(t, id, _permission);
        if (!ok) c.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
    }
}

/// <summary>LH-080: 403 when the company's plan does not include the module the action belongs to.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RequireFeatureAttribute : Attribute, IAsyncAuthorizationFilter
{
    private readonly LedgerHub.Domain.Platform.PlanFeatures _feature;
    public RequireFeatureAttribute(LedgerHub.Domain.Platform.PlanFeatures feature) => _feature = feature;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext c)
    {
        var u = c.HttpContext.User;
        if (u.Identity?.IsAuthenticated != true) { c.Result = new UnauthorizedResult(); return; }
        if (!Guid.TryParse(u.FindFirstValue(Claims.Tenant), out var t)) { c.Result = new UnauthorizedResult(); return; }
        var svc = new EntitlementService(c.HttpContext.RequestServices.GetRequiredService<LedgerHub.Infrastructure.Persistence.TenantDbFactory>(), t);
        if (!await svc.HasAsync(_feature)) c.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
    }
}

/// <summary>Puts the company's module flags in ViewData so the layout can hide what the plan does not include.</summary>
public class FeatureViewDataFilter : IAsyncActionFilter
{
    private readonly LedgerHub.Infrastructure.Persistence.TenantDbFactory _f;
    public FeatureViewDataFilter(LedgerHub.Infrastructure.Persistence.TenantDbFactory f) => _f = f;

    public async Task OnActionExecutionAsync(ActionExecutingContext c, ActionExecutionDelegate next)
    {
        if (c.HttpContext.User.Identity?.IsAuthenticated == true
            && Guid.TryParse(c.HttpContext.User.FindFirstValue(Claims.Tenant), out var t))
        {
            var features = await new EntitlementService(_f, t).FeaturesAsync();
            if (c.Controller is Controller mc) mc.ViewData["Features"] = features;
        }
        await next();
    }
}

/// <summary>
/// LH-081: a suspended or archived company can still read, but every write is refused with 403.
/// Signing in and out and the health endpoint stay open, so a company can always see its own state.
/// </summary>
public class TenantLifecycleFilter : IAsyncActionFilter
{
    private readonly LedgerHub.Infrastructure.Persistence.TenantDbFactory _f;
    public TenantLifecycleFilter(LedgerHub.Infrastructure.Persistence.TenantDbFactory f) => _f = f;

    private static readonly string[] AlwaysOpen = { "/Account", "/Billing", "/Console", "/health" };

    public async Task OnActionExecutionAsync(ActionExecutingContext c, ActionExecutionDelegate next)
    {
        var req = c.HttpContext.Request;
        var write = !(HttpMethods.IsGet(req.Method) || HttpMethods.IsHead(req.Method) || HttpMethods.IsOptions(req.Method));
        if (write
            && c.HttpContext.User.Identity?.IsAuthenticated == true
            && Guid.TryParse(c.HttpContext.User.FindFirstValue(Claims.Tenant), out var t)
            && !AlwaysOpen.Any(p => req.Path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase)))
        {
            var sub = await new SubscriptionService(_f).GetAsync(t);
            if (sub.ReadOnly)
            {
                var loc = c.HttpContext.RequestServices.GetService<Microsoft.Extensions.Localization.IStringLocalizer<SharedResource>>();
                c.Result = new ContentResult
                {
                    StatusCode = StatusCodes.Status403Forbidden,
                    Content = loc?["ReadOnlyCompany"].Value ?? "This company is read-only."
                };
                return;
            }
        }
        await next();
    }
}

/// <summary>LH-081: the platform console is for operators only, by email, from the platform settings.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RequirePlatformOperatorAttribute : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext c)
    {
        var u = c.HttpContext.User;
        if (u.Identity?.IsAuthenticated != true) { c.Result = new UnauthorizedResult(); return; }
        var svc = new SubscriptionService(c.HttpContext.RequestServices
            .GetRequiredService<LedgerHub.Infrastructure.Persistence.TenantDbFactory>());
        if (!await svc.IsOperatorAsync(u.FindFirstValue(ClaimTypes.Email)))
            c.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
    }
}
