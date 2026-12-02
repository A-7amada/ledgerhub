using System.Security.Claims;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LedgerHub.Web.Controllers;

public class AccountController : Controller
{
    private readonly AuthService _auth;
    public AccountController(AuthService auth) => _auth = auth;

    [HttpPost, EnableRateLimiting("login")]
    public async Task<IActionResult> Login(string company, string userName, string password, string? totp)
    {
        var r = await _auth.LoginAsync(company ?? "", userName ?? "", password ?? "", totp);
        if (r.Status != LoginStatus.Success)
            return StatusCode(r.Status is LoginStatus.LockedOut ? 423 : 401, new { status = r.Status.ToString() });
        var id = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, r.UserId!.Value.ToString()),
            new Claim(Claims.Tenant, r.TenantId!.Value.ToString()),
            new Claim(ClaimTypes.Name, userName!)
        }, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(new ClaimsPrincipal(id));
        return Ok(new { status = "Success" });
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync();
        return Ok();
    }
}
