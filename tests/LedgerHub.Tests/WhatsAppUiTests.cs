using System.Net;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Workforce;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-072 screen
public class WhatsAppUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _t; private Guid _u;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture(); (_t, _, _) = await _f.Company("acme");
        await using (var db = _f.Factory.Create(_t))
        {
            var adminRole = await db.Roles.FirstAsync(r => r.Name == "Admin");
            var u = new AppUser { TenantId = _t, UserName = "worker1", Email = "w1@x.com", RoleId = adminRole.Id, PasswordHash = PasswordHasher.Hash("Worker-pass-1") };
            db.Users.Add(u);
            await db.SaveChangesAsync();
            _u = u.Id;
        }
        var es = new EmployeeService(_f.Factory, _t, new FieldCrypto(new byte[32]));
        var e = await es.AddAsync("E1", "عامل", "Worker One", null, null, new DateOnly(2026, 1, 1), 8000m);
        await using (var db = _f.Factory.Create(_t))
        {
            (await db.Employees.FirstAsync(x => x.Id == e.Id)).UserId = _u;
            var run = new PayrollRun { TenantId = _t, Year = 2026, Month = 11, Status = "Approved", PreparedBy = _u };
            db.PayrollRuns.Add(run);
            db.PayrollLines.Add(new PayrollLine { TenantId = _t, RunId = run.Id, EmployeeId = e.Id, Basic = 8000m, Gross = 8000m, Net = 7000m, Tax = 700m, Insurance = 300m });
            await db.SaveChangesAsync();
        }
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString));
    }
    public async Task DisposeAsync() { _app.Dispose(); await _f.DisposeAsync(); }

    private async Task<HttpClient> Login()
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string> { ["company"] = "acme", ["userName"] = "worker1", ["password"] = "Worker-pass-1" }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return c;
    }

    [Fact]
    public async Task A_user_links_a_number_then_the_bot_answers_a_payslip_question()
    {
        var anon = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        Assert.NotEqual(HttpStatusCode.OK, (await anon.GetAsync("/WhatsApp")).StatusCode);

        var w = await Login();
        var start = await w.PostAsync("/WhatsApp/Start", new FormUrlEncodedContent(new Dictionary<string, string> { ["number"] = "+201000000001" }));
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        var bot = new WhatsAppBotService(_f.Factory, _t);
        var fresh = await bot.StartLinkAsync(_u, "+201000000001");
        var verify = await w.PostAsync("/WhatsApp/Verify", new FormUrlEncodedContent(new Dictionary<string, string> { ["number"] = "+201000000001", ["code"] = fresh }));
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        Assert.Equal(_u, await bot.ResolveAsync("+201000000001"));

        var sim = await w.PostAsync("/WhatsApp/Simulate", new FormUrlEncodedContent(new Dictionary<string, string> { ["text"] = "payslip" }));
        Assert.Equal(HttpStatusCode.OK, sim.StatusCode);
        var html = System.Net.WebUtility.HtmlDecode(await sim.Content.ReadAsStringAsync());
        Assert.Contains("net 7,000.00", html);
        Assert.Contains("payslip", html);
    }
}
