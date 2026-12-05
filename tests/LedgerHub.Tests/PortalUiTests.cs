using System.Net;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Workforce;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-070 screen
public class PortalUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _t;
    private Guid _e1; private Guid _e2; private Guid _typeId;
    static readonly DateOnly D = new(2026, 12, 10);

    public async Task InitializeAsync()
    {
        _f = new S2Fixture(); (_t, _, _) = await _f.Company("acme");
        var es = new EmployeeService(_f.Factory, _t, new FieldCrypto(new byte[32]));
        var e1 = await es.AddAsync("E1", "عامل", "Worker One", null, null, new DateOnly(2026, 1, 1), 8000m);
        var e2 = await es.AddAsync("E2", "عامل", "Worker Two", null, null, new DateOnly(2026, 1, 1), 5000m);
        _e1 = e1.Id; _e2 = e2.Id;
        await using (var db = _f.Factory.Create(_t))
        {
            var adminRole = await db.Roles.FirstAsync(r => r.Name == "Admin");
            var w1 = new AppUser { TenantId = _t, UserName = "worker1", Email = "w1@x.com", RoleId = adminRole.Id, PasswordHash = PasswordHasher.Hash("Worker-pass-1") };
            db.Users.Add(w1);
            await db.SaveChangesAsync();
            (await db.Employees.FirstAsync(x => x.Id == _e1)).UserId = w1.Id;
            var run = new PayrollRun { TenantId = _t, Year = 2026, Month = 11, Status = "Approved", PreparedBy = w1.Id };
            db.PayrollRuns.Add(run);
            db.PayrollLines.Add(new PayrollLine { TenantId = _t, RunId = run.Id, EmployeeId = _e1, Basic = 8000m, Gross = 8000m, Net = 7000m, Tax = 700m, Insurance = 300m });
            db.PayrollLines.Add(new PayrollLine { TenantId = _t, RunId = run.Id, EmployeeId = _e2, Basic = 5000m, Gross = 5000m, Net = 4400m, Tax = 400m, Insurance = 200m });
            var lt = new LeaveType { TenantId = _t, Code = "ANNUAL", Name = "Annual", AnnualDays = 21m, CarryOverMax = 5m };
            db.LeaveTypes.Add(lt);
            await db.SaveChangesAsync();
            _typeId = lt.Id;
            db.LeaveLedger.Add(new LeaveLedgerEntry { TenantId = _t, EmployeeId = _e1, LeaveTypeId = lt.Id, Year = 2026, Days = 21m, Kind = "Accrual" });
            await db.SaveChangesAsync();
            await new ApprovalService(_f.Factory, _t).AddChainAsync("leave", 0, null, (1, adminRole.Id, null));
        }
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString));
    }
    public async Task DisposeAsync() { _app.Dispose(); await _f.DisposeAsync(); }

    private async Task<HttpClient> Login(string user, string pass)
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string> { ["company"] = "acme", ["userName"] = user, ["password"] = pass }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return c;
    }

    [Fact]
    public async Task Worker_portal_shows_only_my_payslip_and_takes_a_leave_request()
    {
        var anon = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        Assert.NotEqual(HttpStatusCode.OK, (await anon.GetAsync("/Portal")).StatusCode);

        var w = await Login("worker1", "Worker-pass-1");
        var html = System.Net.WebUtility.HtmlDecode(await w.GetStringAsync("/Portal"));
        Assert.Contains("Worker One", html);
        Assert.Contains("7,000.00", html);
        Assert.DoesNotContain("4,400.00", html);
        Assert.Contains("2026-11", html);

        var posted = await w.PostAsync("/Portal/RequestLeave", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["typeId"] = _typeId.ToString(), ["from"] = "2026-12-10", ["to"] = "2026-12-11",
        }));
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var after = System.Net.WebUtility.HtmlDecode(await posted.Content.ReadAsStringAsync());
        Assert.Contains("Pending", after);
        Assert.Contains("2026-12-10", after);

        await using var db = _f.Factory.Create(_t);
        var leave = await db.LeaveRequests.FirstAsync();
        Assert.Equal(_e1, leave.EmployeeId); Assert.Equal(2m, leave.Days); Assert.Equal("Pending", leave.Status);
    }

    [Fact]
    public async Task Hr_links_a_sign_in_to_an_employee_and_that_worker_sees_their_own_payslip()
    {
        Guid w2;
        await using (var db = _f.Factory.Create(_t))
        {
            var adminRole = await db.Roles.FirstAsync(r => r.Name == "Admin");
            var u = new AppUser { TenantId = _t, UserName = "worker2", Email = "w2@x.com", RoleId = adminRole.Id, PasswordHash = PasswordHasher.Hash("Worker-pass-2") };
            db.Users.Add(u);
            await db.SaveChangesAsync();
            w2 = u.Id;
        }

        var hr = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.OK, (await hr.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["company"] = "acme", ["userName"] = "worker1", ["password"] = "Worker-pass-1",
        }))).StatusCode);

        var linked = await hr.PostAsync("/Employees/LinkUser", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["employeeId"] = _e2.ToString(), ["userId"] = w2.ToString(),
        }));
        Assert.Equal(HttpStatusCode.Redirect, linked.StatusCode);

        await using (var db = _f.Factory.Create(_t))
            Assert.Equal(w2, (await db.Employees.FirstAsync(x => x.Id == _e2)).UserId);

        var w = await Login("worker2", "Worker-pass-2");
        var html = System.Net.WebUtility.HtmlDecode(await w.GetStringAsync("/Portal"));
        Assert.Contains("Worker Two", html);
        Assert.Contains("4,400.00", html);
        Assert.DoesNotContain("7,000.00", html);
    }
}
