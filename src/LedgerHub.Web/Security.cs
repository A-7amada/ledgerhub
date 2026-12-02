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
