using System.Net;
using System.Text.RegularExpressions;
using LedgerHub.Domain.Workforce;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-103: the claims screen submits a claim with a receipt, the approver approves it, and reconciliation matches the post.
[Collection("env")]
public class ClaimsUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _emp; private Guid _t;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture();
        var (t, _, _) = await _f.Company("acme");
        _t = t;
        await using (var db = _f.Factory.Create(t))
        {
            var viewer = await db.Roles.FirstAsync(r => r.Name == "Viewer");
            db.Users.Add(new LedgerHub.Domain.Identity.AppUser { TenantId = t, UserName = "viewer", Email = "v@x.com", RoleId = viewer.Id, PasswordHash = PasswordHasher.Hash("Viewer-pass-1") });
            var adminRole = await db.Roles.FirstAsync(r => r.Name == "Admin");
            db.Users.Add(new LedgerHub.Domain.Identity.AppUser { TenantId = t, UserName = "approver", Email = "ap@x.com", RoleId = adminRole.Id, PasswordHash = PasswordHasher.Hash("Approve-pass-1") });
            var e = new Employee { TenantId = t, Code = "E1", NameAr = "أحمد", NameEn = "Ahmed", HireDate = new DateOnly(2026, 1, 1), BasicSalary = 8000 };
            db.Employees.Add(e);
            await db.SaveChangesAsync();
            _emp = e.Id;
        }
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString));
    }

    public async Task DisposeAsync() { _app.Dispose(); await _f.DisposeAsync(); }

    private async Task<HttpClient> Login(string user, string password)
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["company"] = "acme", ["userName"] = user, ["password"] = password }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return c;
    }

    private static string Token(string html) =>
        Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;

    [Fact]
    public async Task T1_a_claim_is_submitted_with_a_receipt_then_approved_and_reconciled()
    {
        var c = await Login("admin", "Right-pass-1");
        var page = await c.GetStringAsync("/Claims");
        Assert.Contains("Expense claims", page);
        Assert.Contains("Submit a claim", page);

        using var form = new MultipartFormDataContent
        {
            { new StringContent(_emp.ToString()), "employeeId" },
            { new StringContent("2026-06-10"), "claimDate" },
            { new StringContent("Taxi"), "desc1" },
            { new StringContent("5100"), "account1" },
            { new StringContent("120.50"), "amount1" },
            { new StringContent("Hotel"), "desc2" },
            { new StringContent("5200"), "account2" },
            { new StringContent("300"), "amount2" },
            { new StringContent(Token(page)), "__RequestVerificationToken" }
        };
        var receipt = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        receipt.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        form.Add(receipt, "receipt", "taxi.png");

        var create = await c.PostAsync("/Claims/Create", form);
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        page = await c.GetStringAsync("/Claims");
        Assert.Contains("Taxi", page);
        Assert.Contains("420.50", page);
        Assert.Contains("Submitted", page);
        Assert.Contains("Taxi 5100 120.50 (Receipt)", page);
        Assert.Contains("Hotel 5200 300.00", page);

        // The submitter cannot approve their own claim, so a second finance user approves it.
        var a = await Login("approver", "Approve-pass-1");
        page = await a.GetStringAsync("/Claims");
        var claimId = Regex.Match(page, @"/Claims/Approve""[^>]*>\s*<input type=""hidden"" name=""id"" value=""([0-9a-f-]+)""");
        Assert.True(claimId.Success, "the approve button should carry the claim id");
        var approve = await a.PostAsync("/Claims/Approve", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["id"] = claimId.Groups[1].Value, ["__RequestVerificationToken"] = Token(page) }));
        Assert.Equal(HttpStatusCode.Redirect, approve.StatusCode);
        Assert.Contains("Approved", await a.GetStringAsync("/Claims"));

        // Nothing external carries this amount yet, so reconciliation shows the claim unpaired.
        var rec = await a.GetStringAsync("/Claims/Reconcile");
        Assert.Contains("EC-", rec);
        Assert.Contains("No match", rec);

        // Once the PeopleHub side posts the same expense, both rows pair up.
        await new LedgerService(_f.Factory, _t).PostAsync(new DateOnly(2026, 6, 11), "PeopleHub expense claim EXT-1 approved",
            new[] { new PostingLine("5100", 420.50m, 0), new PostingLine("2100", 0, 420.50m) }, "peoplehub_expense");
        rec = await a.GetStringAsync("/Claims/Reconcile");
        Assert.Contains("Matched", rec);
        Assert.DoesNotContain("No match", rec);
        Assert.Contains("PeopleHub", rec);
    }

    [Fact]
    public async Task T2_a_viewer_reads_the_screens_but_cannot_post()
    {
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await v.GetAsync("/Claims")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await v.GetAsync("/Claims/Reconcile")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Claims/Approve", new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = Guid.NewGuid().ToString() }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Claims/Reject", new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = Guid.NewGuid().ToString(), ["reason"] = "x" }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Claims/Create", new FormUrlEncodedContent(new Dictionary<string, string> { ["employeeId"] = _emp.ToString(), ["claimDate"] = "2026-06-10", ["desc1"] = "X", ["account1"] = "5100", ["amount1"] = "1" }))).StatusCode);
    }
}
