using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Web.Controllers;

/// <summary>
/// LH-083 onboarding wizard: company profile, plan, first sign-in and optional opening balances.
/// The chart of accounts comes from the template the platform seeds, so a new company can post at once.
/// </summary>
[AllowAnonymous]
public class SignupController : Controller
{
    private readonly TenantDbFactory _f;
    public SignupController(TenantDbFactory f) => _f = f;

    public async Task<IActionResult> Index()
    {
        // The three plans are part of the product, not data: make sure they exist before offering them.
        await new PlatformService(_f).EnsureDefaultPlansAsync();
        await using var plat = _f.Create(null, asAppRole: false);
        ViewBag.Plans = await plat.Plans.AsNoTracking().OrderBy(p => p.MinEmployees).ToListAsync();
        return View();
    }

    [HttpPost]
    public async Task<IActionResult> Index(string name, string shortName, string email, string password,
        Guid? planId, DateOnly? openingDate, string? opening)
    {
        await using var plat = _f.Create(null, asAppRole: false);
        ViewBag.Plans = await plat.Plans.AsNoTracking().OrderBy(p => p.MinEmployees).ToListAsync();
        try
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(shortName))
                throw new DomainRuleException("A company name and a short name are needed.");
            if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
                throw new DomainRuleException("A valid email is needed for the first sign-in.");
            if ((password ?? "").Length < 8) throw new DomainRuleException("The password needs at least 8 characters.");
            var shortLower = shortName.Trim().ToLowerInvariant();
            if (await plat.Tenants.AnyAsync(t => t.ShortName == shortLower))
                throw new DomainRuleException("That short name is already taken.");

            // LH-151: a bad opening line used to be found only after the company, its roles, its user and its
            // chart of accounts were written, so the signup failed and left a half-built company behind. The lines
            // are parsed first. A plan is still optional: no plan means no module restriction (EntitlementService).
            var lines = ParseOpening(opening);

            var tenant = await new PlatformService(_f).CreateCompanyAsync(name.Trim(), shortLower, email.Trim(), password!, planId);
            // LH-081: every new company starts on a trial; its length is a platform setting.
            await new SubscriptionService(_f).StartTrialAsync(tenant.Id);

            if (lines.Count > 0)
                await new LedgerService(_f, tenant.Id).PostAsync(openingDate ?? DateOnly.FromDateTime(DateTime.UtcNow),
                    "Opening balances", lines, sourceType: "opening");

            return Redirect($"/Account/Login?company={shortLower}&created=1");
        }
        catch (DomainRuleException ex)
        {
            ViewBag.Error = ex.Message;
            return View();
        }
        catch (DbUpdateException)
        {
            ViewBag.Error = "That short name is already taken.";
            return View();
        }
    }

    /// <summary>Lines of "code,debit,credit"; either amount may be left empty.</summary>
    public static List<PostingLine> ParseOpening(string? text)
    {
        var res = new List<PostingLine>();
        foreach (var raw in (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = raw.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length < 3) throw new DomainRuleException($"Opening balance line '{raw}' needs code, debit, credit.");
            decimal D(int i)
            {
                if (string.IsNullOrWhiteSpace(parts[i])) return 0m;
                if (!decimal.TryParse(parts[i], System.Globalization.NumberStyles.Number,
                        System.Globalization.CultureInfo.InvariantCulture, out var amount))
                    throw new DomainRuleException($"Opening balance line '{raw}' has an amount that is not a number.");
                return amount;
            }
            res.Add(new PostingLine(parts[0], D(1), D(2)));
        }
        return res;
    }
}
