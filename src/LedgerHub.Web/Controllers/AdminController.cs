using LedgerHub.Domain.Identity;
using Microsoft.AspNetCore.Mvc;

namespace LedgerHub.Web.Controllers;

[RequirePermission(Permissions.UsersManage)]
public class AdminController : Controller
{
    public IActionResult Ping() => Ok(new { ok = true });
}
