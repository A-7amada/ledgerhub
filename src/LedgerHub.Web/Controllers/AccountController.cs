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

    [HttpGet]
    public IActionResult Login() => View();

    [HttpPost, EnableRateLimiting("login")]
    public async Task<IActionResult> Login(string company, string userName, string password, string? totp, string? returnUrl = null)
    {
        var r = await _auth.LoginAsync(company ?? "", userName ?? "", password ?? "", totp);
        var form = returnUrl != null;
        if (r.Status != LoginStatus.Success && form)
        {
            ViewData["Failed"] = true;
            return View();
        }
        if (r.Status != LoginStatus.Success)
            return StatusCode(r.Status is LoginStatus.LockedOut ? 423 : 401, new { status = r.Status.ToString() });
        var id = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, r.UserId!.Value.ToString()),
            new Claim(Claims.Tenant, r.TenantId!.Value.ToString()),
            new Claim(ClaimTypes.Name, userName!),
            new Claim(ClaimTypes.Email, r.Email ?? "")
        }, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(new ClaimsPrincipal(id));
        if (form) return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/");
        return Ok(new { status = "Success" });
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync();
        return Ok();
    }
}
