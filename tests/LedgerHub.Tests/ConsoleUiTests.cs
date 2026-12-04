using System.Net;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

public class ConsoleUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _t;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture();
        (_t, _, _) = await _f.Company("acme");
        await using (var db = _f.Factory.Create(_t))
        {
            var viewer = await db.Roles.FirstAsync(r => r.Name == "Viewer");
            db.Users.Add(new AppUser { TenantId = _t, UserName = "viewer", Email = "v@x.com", RoleId = viewer.Id, PasswordHash = PasswordHasher.Hash("Viewer-pass-1") });
            await db.SaveChangesAsync();
        }
        await new LedgerService(_f.Factory, _t).PostAsync(new DateOnly(2026, 12, 10), "x", new[] { new PostingLine("1000", 123.45m, 0), new PostingLine("4000", 0, 123.45m) });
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
    public async Task Anonymous_gets_401()
    {
        var c = _app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/Finance/TrialBalance")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/Approvals")).StatusCode);
    }

    [Fact]
    public async Task Viewer_sees_trial_balance_with_posted_amounts_but_not_jobs()
    {
        var c = await Login("viewer", "Viewer-pass-1");
        var r = await c.GetAsync("/Finance/TrialBalance?from=2026-12-01&to=2026-12-31");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var html = await r.Content.ReadAsStringAsync();
        Assert.Contains("123.45", html); Assert.Contains("1000", html);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/Jobs")).StatusCode);
        var csv = await c.GetAsync("/Finance/TrialBalanceCsv?from=2026-12-01&to=2026-12-31");
        Assert.Contains("code,name,debit,credit,balance", await csv.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Admin_sees_jobs_page_and_approvals_inbox()
    {
        var c = await Login("admin", "Right-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/Jobs")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/Approvals")).StatusCode);
    }

    [Fact]
    public async Task Arabic_trial_balance_is_rtl()
    {
        var c = await Login("admin", "Right-pass-1");
        await c.PostAsync("/Home/SetLanguage", new FormUrlEncodedContent(new Dictionary<string, string> { ["culture"] = "ar", ["returnUrl"] = "/" }));
        var html = System.Net.WebUtility.HtmlDecode(await (await c.GetAsync("/Finance/TrialBalance")).Content.ReadAsStringAsync());
        Assert.Contains("ميزان المراجعة", html); Assert.Contains("dir=\"rtl\"", html);
    }

    [Fact]
    public async Task Login_form_signs_in_and_redirects_and_bad_password_shows_error()
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/Account/Login")).StatusCode);
        var bad = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string> { ["company"] = "acme", ["userName"] = "viewer", ["password"] = "nope", ["returnUrl"] = "/" }));
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        var good = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string> { ["company"] = "acme", ["userName"] = "viewer", ["password"] = "Viewer-pass-1", ["returnUrl"] = "/" }));
        Assert.Equal(HttpStatusCode.Redirect, good.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/Finance/TrialBalance")).StatusCode);
    }

    [Fact]
    public async Task Admin_sees_audit_log_with_denied_attempt_and_viewer_is_forbidden()
    {
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.Forbidden, (await v.GetAsync("/Audit")).StatusCode);
        var a = await Login("admin", "Right-pass-1");
        var r = await a.GetAsync("/Audit?kind=permission.denied");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("permission.denied", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Employees_and_payroll_screens_prepare_approve_post_and_report()
    {
        Environment.SetEnvironmentVariable("LEDGERHUB_DATA_KEY", Convert.ToBase64String(new byte[32]));
        await using (var db = _f.Factory.Create(_t))
        {
            var adminRole = await db.Roles.FirstAsync(r => r.Name == "Admin");
            db.Users.Add(new AppUser { TenantId = _t, UserName = "boss", Email = "b@x.com", RoleId = adminRole.Id, PasswordHash = PasswordHasher.Hash("Boss-pass-1") });
            await db.SaveChangesAsync();
        }
        var a = await Login("admin", "Right-pass-1");
        Task<HttpResponseMessage> Post(HttpClient c, string url, params (string, string)[] kv) =>
            c.PostAsync(url, new FormUrlEncodedContent(kv.ToDictionary(x => x.Item1, x => x.Item2)));
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync("/Employees")).StatusCode);
        await Post(a, "/Employees/Add", ("code", "E1"), ("nameEn", "Ahmed"), ("nameAr", "أحمد"), ("hire", "2026-01-01"), ("basic", "8000"));
        Assert.Contains("E1", await a.GetStringAsync("/Employees"));
        await Post(a, "/Payroll/Prepare", ("year", "2026"), ("month", "12"));
        var page = await a.GetStringAsync("/Payroll");
        Assert.Contains("2026-12", page); Assert.Contains("Draft", page);
        // preparer cannot approve: the error is shown
        var id = System.Text.RegularExpressions.Regex.Match(page, "name=\"id\" value=\"([0-9a-f-]{36})\"").Groups[1].Value;
        var denied = await Post(a, "/Payroll/Approve", ("id", id)); // redirect is followed, so the message is on this response
        Assert.Contains("cannot approve", System.Net.WebUtility.HtmlDecode(await denied.Content.ReadAsStringAsync()));
        var b = await Login("boss", "Boss-pass-1");
        await Post(b, "/Payroll/Approve", ("id", id));
        await Post(b, "/Payroll/Post", ("id", id));
        Assert.Contains("Posted", await b.GetStringAsync("/Payroll"));
        Assert.Contains("2026-12", await b.GetStringAsync("/Payroll/Labour?year=2026"));
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(v, "/Payroll/Prepare", ("year", "2027"), ("month", "1"))).StatusCode);
    }

    [Fact]
    public async Task Journal_screen_posts_balanced_entry_rejects_unbalanced_and_viewer_cannot_post()
    {
        var a = await Login("admin", "Right-pass-1");
        Task<HttpResponseMessage> Send(HttpClient c, string d1, string d2) => c.PostAsync("/Finance/PostJournal", new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("date", "2026-12-12"), new("description", "Opening"),
            new("code", "1000 Cash"), new("debit", d1), new("credit", "0"),
            new("code", "3000 Equity"), new("debit", "0"), new("credit", d2),
        }));
        var bad = await Send(a, "100", "90");
        Assert.Contains("does not balance", await bad.Content.ReadAsStringAsync());
        var ok = await Send(a, "100", "100");
        Assert.Contains("Journal posted", await ok.Content.ReadAsStringAsync());
        Assert.Contains("Opening", await a.GetStringAsync("/Finance/Journals"));
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(v, "100", "100")).StatusCode);
    }

    [Fact]
    public async Task Integration_screen_admin_can_pair_and_rotate_viewer_gets_403()
    {
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.Forbidden, (await v.GetAsync("/Integration")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Integration/Rotate", new FormUrlEncodedContent(new Dictionary<string, string>()))).StatusCode);
        var c = await Login("admin", "Right-pass-1");
        var html = await (await c.GetAsync("/Integration")).Content.ReadAsStringAsync();
        Assert.Contains("Linked to PeopleHub", html);
        var code = await c.PostAsync("/Integration/PairingCode", new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.Equal(HttpStatusCode.OK, code.StatusCode);
        Assert.Contains("shown once", await code.Content.ReadAsStringAsync());
        var rot = await c.PostAsync("/Integration/Rotate", new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.Contains("not linked", await rot.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Sales_screen_creates_customer_invoice_and_posts_it_viewer_cannot()
    {
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await v.GetAsync("/Sales")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Sales/AddCustomer", new FormUrlEncodedContent(new Dictionary<string, string> { ["code"] = "C9", ["name"] = "X" }))).StatusCode);
        var c = await Login("admin", "Right-pass-1");
        await c.PostAsync("/Sales/AddCustomer", new FormUrlEncodedContent(new Dictionary<string, string> { ["code"] = "C1", ["name"] = "Nile Trading", ["taxId"] = "123456789" }));
        await using var db = _f.Factory.Create(_t);
        var cust = await db.Parties.FirstAsync(p => p.Code == "C1");
        await c.PostAsync("/Sales/Create", new FormUrlEncodedContent(new[] {
            new KeyValuePair<string, string>("customerId", cust.Id.ToString()), new("date", "2026-12-10"), new("taxRate", "14"),
            new("desc", "Consulting"), new("qty", "2"), new("price", "100"), new("desc", ""), new("qty", "1"), new("price", "0"), new("desc", ""), new("qty", "1"), new("price", "0") }));
        var html = await (await c.GetAsync("/Sales")).Content.ReadAsStringAsync();
        Assert.Contains("INV-00001", html); Assert.Contains("228.00", html); Assert.Contains("Draft", html);
        var inv = await db.SalesInvoices.FirstAsync();
        await c.PostAsync("/Sales/Submit", new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = inv.Id.ToString() }));
        html = await (await c.GetAsync("/Sales")).Content.ReadAsStringAsync();
        Assert.True(html.Contains("Posted") || html.Contains("PendingApproval"));
    }

    [Fact]
    public async Task Inventory_screen_receive_issue_valuation_and_negative_blocked()
    {
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await v.GetAsync("/Inventory")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Inventory/AddWarehouse", new FormUrlEncodedContent(new Dictionary<string, string> { ["code"] = "W", ["name"] = "W" }))).StatusCode);
        var c = await Login("admin", "Right-pass-1");
        FormUrlEncodedContent F(params (string, string)[] kv) => new(kv.Select(x => new KeyValuePair<string, string>(x.Item1, x.Item2)));
        await c.PostAsync("/Inventory/AddWarehouse", F(("code", "W1"), ("name", "Main")));
        await c.PostAsync("/Inventory/AddItem", F(("code", "I1"), ("nameEn", "Widget")));
        await using var db = _f.Factory.Create(_t);
        var item = (await db.Items.FirstAsync()).Id; var wh = (await db.Warehouses.FirstAsync()).Id;
        await c.PostAsync("/Inventory/Receive", F(("itemId", item.ToString()), ("warehouseId", wh.ToString()), ("date", "2026-12-10"), ("qty", "10"), ("unitCost", "12.5")));
        await c.PostAsync("/Inventory/Issue", F(("itemId", item.ToString()), ("warehouseId", wh.ToString()), ("date", "2026-12-10"), ("qty", "4")));
        var html = await (await c.GetAsync("/Inventory")).Content.ReadAsStringAsync();
        Assert.Contains("75.00", html);
        var bad = await c.PostAsync("/Inventory/Issue", F(("itemId", item.ToString()), ("warehouseId", wh.ToString()), ("date", "2026-12-10"), ("qty", "99")));
        Assert.Contains("Insufficient stock", await bad.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Inventory_screen_ships_and_receives_a_transfer()
    {
        var c = await Login("admin", "Right-pass-1");
        FormUrlEncodedContent F(params (string, string)[] kv) => new(kv.Select(x => new KeyValuePair<string, string>(x.Item1, x.Item2)));
        await c.PostAsync("/Inventory/AddWarehouse", F(("code", "W1"), ("name", "Main")));
        await c.PostAsync("/Inventory/AddWarehouse", F(("code", "W2"), ("name", "Branch")));
        await c.PostAsync("/Inventory/AddItem", F(("code", "I1"), ("nameEn", "Widget")));
        await using var db = _f.Factory.Create(_t);
        var item = (await db.Items.FirstAsync()).Id; var w1 = (await db.Warehouses.FirstAsync(w => w.Code == "W1")).Id; var w2 = (await db.Warehouses.FirstAsync(w => w.Code == "W2")).Id;
        await c.PostAsync("/Inventory/Receive", F(("itemId", item.ToString()), ("warehouseId", w1.ToString()), ("date", "2026-12-10"), ("qty", "10"), ("unitCost", "10")));
        await c.PostAsync("/Inventory/Ship", F(("itemId", item.ToString()), ("warehouseId", w1.ToString()), ("toWarehouseId", w2.ToString()), ("date", "2026-12-10"), ("qty", "4")));
        var html = await (await c.GetAsync("/Inventory")).Content.ReadAsStringAsync();
        Assert.Contains("IN-TRANSIT", html);
        var tr = await db.StockTransfers.FirstAsync();
        await c.PostAsync("/Inventory/ReceiveTransfer", F(("id", tr.Id.ToString())));
        html = await (await c.GetAsync("/Inventory")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("IN-TRANSIT", html); Assert.Contains("W2", html);
    }

    [Fact]
    public async Task Inventory_screen_stocktake_needs_a_second_approver()
    {
        var c = await Login("admin", "Right-pass-1");
        FormUrlEncodedContent F(params (string, string)[] kv) => new(kv.Select(x => new KeyValuePair<string, string>(x.Item1, x.Item2)));
        await c.PostAsync("/Inventory/AddWarehouse", F(("code", "W1"), ("name", "Main")));
        await c.PostAsync("/Inventory/AddItem", F(("code", "I1"), ("nameEn", "Widget")));
        await using var db = _f.Factory.Create(_t);
        var item = (await db.Items.FirstAsync()).Id; var wh = (await db.Warehouses.FirstAsync()).Id;
        await c.PostAsync("/Inventory/Receive", F(("itemId", item.ToString()), ("warehouseId", wh.ToString()), ("date", "2026-12-10"), ("qty", "10"), ("unitCost", "10")));
        await c.PostAsync("/Inventory/StartStocktake", F(("warehouseId", wh.ToString()), ("date", "2026-12-31")));
        var st = await db.Stocktakes.FirstAsync();
        await c.PostAsync("/Inventory/Count", F(("stocktakeId", st.Id.ToString()), ("itemId", item.ToString()), ("counted", "9")));
        var self = await c.PostAsync("/Inventory/ApproveStocktake", F(("id", st.Id.ToString())));
        Assert.Contains("cannot approve", await self.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Inventory_screen_batches_fefo_and_expiry_alert()
    {
        var c = await Login("admin", "Right-pass-1");
        FormUrlEncodedContent F(params (string, string)[] kv) => new(kv.Select(x => new KeyValuePair<string, string>(x.Item1, x.Item2)));
        await c.PostAsync("/Inventory/AddWarehouse", F(("code", "W1"), ("name", "Main")));
        await c.PostAsync("/Inventory/AddItem", F(("code", "I1"), ("nameEn", "Widget")));
        await using var db = _f.Factory.Create(_t);
        var item = (await db.Items.FirstAsync()).Id; var wh = (await db.Warehouses.FirstAsync()).Id;
        var soon = DateTime.UtcNow.AddDays(5).ToString("yyyy-MM-dd");
        await c.PostAsync("/Inventory/ReceiveBatch", F(("itemId", item.ToString()), ("warehouseId", wh.ToString()), ("date", "2026-01-01"), ("qty", "5"), ("unitCost", "10"), ("batchNo", "B-SOON"), ("expiry", soon)));
        await c.PostAsync("/Inventory/ReceiveBatch", F(("itemId", item.ToString()), ("warehouseId", wh.ToString()), ("date", "2026-01-01"), ("qty", "5"), ("unitCost", "10"), ("batchNo", "B-LATE"), ("expiry", "2099-01-01")));
        var html = await (await c.GetAsync("/Inventory")).Content.ReadAsStringAsync();
        Assert.Contains("B-SOON", html); Assert.DoesNotContain("B-LATE", html.Substring(html.IndexOf("alert-warning")));
        await c.PostAsync("/Inventory/IssueFefo", F(("itemId", item.ToString()), ("warehouseId", wh.ToString()), ("date", "2026-01-02"), ("qty", "5")));
        Assert.Equal(0m, (await db.StockBatches.FirstAsync(b => b.BatchNo == "B-SOON")).Quantity);
        Assert.Equal(5m, (await db.StockBatches.FirstAsync(b => b.BatchNo == "B-LATE")).Quantity);
    }

    [Fact]
    public async Task Mapping_screen_admin_can_change_viewer_gets_403()
    {
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.Forbidden, (await v.GetAsync("/Integration/Mapping")).StatusCode);
        var c = await Login("admin", "Right-pass-1");
        var html = await (await c.GetAsync("/Integration/Mapping")).Content.ReadAsStringAsync();
        Assert.Contains("netPayable", html);
        var r = await c.PostAsync("/Integration/SetMapping", new FormUrlEncodedContent(new Dictionary<string, string> { ["component"] = "tax", ["account"] = "5100 Purchases and expenses" }));
        Assert.Contains("5100 Purchases and expenses\" selected", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Trial_balance_screen_closes_a_period_and_viewer_gets_403()
    {
        var v = await Login("viewer", "Viewer-pass-1");
        var body = new FormUrlEncodedContent(new Dictionary<string, string> { ["year"] = "2026", ["month"] = "1" });
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Finance/ClosePeriod", body)).StatusCode);
        var a = await Login("admin", "Right-pass-1");
        var r = await a.PostAsync("/Finance/ClosePeriod", new FormUrlEncodedContent(new Dictionary<string, string> { ["year"] = "2026", ["month"] = "1" }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = _f.Factory.Create(_t);
        Assert.True((await db.FiscalPeriods.FirstAsync(p => p.Year == 2026 && p.Month == 1)).IsClosed);
        var html = await a.GetStringAsync("/Finance/TrialBalance?from=2026-01-01&to=2026-01-31");
        Assert.Contains("Close period", html);
    }

    [Fact]
    public async Task Reconciliation_screen_shows_green_and_red_and_viewer_gets_403()
    {
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.Forbidden, (await v.GetAsync("/Integration/Reconciliation")).StatusCode);
        async Task Post(string runId, string ev, params (string C, decimal A)[] lines)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(new { runId, period = "2026-12", calcVersion = 1, currency = "EGP",
                lines = lines.Select(l => new { component = l.C, amount = l.A }).ToArray() });
            using var d = System.Text.Json.JsonDocument.Parse(json);
            await new PayrollEventPoster(_f.Factory, _t).PostAsync(d.RootElement.Clone(), ev);
        }
        await Post("run-ok", "ev-ok", ("basic", 1000m), ("netPayable", 1000m));
        await Post("run-bad", "ev-bad", ("basic", 100.004m), ("allowances", 100.004m), ("overtime", 100.004m), ("netPayable", 300.004m));
        using (var d = System.Text.Json.JsonDocument.Parse("{\"claimId\":\"EXP-SCREEN\",\"employeeExternalId\":\"ph-1\",\"amount\":75,\"currency\":\"EGP\"}"))
            await new EmployeeMoneyEventPoster(_f.Factory, _t).PostAsync("expense.approved", d.RootElement.Clone());
        var c = await Login("admin", "Right-pass-1");
        var html = await c.GetStringAsync("/Integration/Reconciliation");
        Assert.Contains("run-ok", html); Assert.Contains("run-bad", html);
        Assert.Contains("bg-success", html); Assert.Contains("bg-danger", html);
        Assert.Contains("peoplehub_expense", html); // LH-140 money events show on the same screen
        Assert.Equal(HttpStatusCode.Forbidden, (await v.GetAsync("/Integration/Health")).StatusCode);
        var health = await c.GetStringAsync("/Integration/Health");
        Assert.Contains("Integration health", health);
    }
}
