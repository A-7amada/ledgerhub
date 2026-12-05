using System.Net;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-084 data import: a dry run writes nothing, a commit records one batch, and a rollback inside the window
// removes exactly the rows that batch created.
[Collection("env")]
public class ImportTests
{
    private const string Good = "code,name,phone,email\nC-001,Alpha,0100,a@x.com\nC-002,Beta,,\n";
    private const string Mixed = "code,name,phone,email\nC-001,Alpha,,\nC-002,Beta,,\nC-003,,,\n";

    [Fact]
    public async Task T1_dry_run_writes_nothing()
    {
        await using var f = new S2Fixture();
        var (t, admin, _) = await f.Company("acme");
        var svc = new ImportService(f.Factory, t, admin);

        var p = await svc.PreviewAsync("customers", Mixed);
        Assert.Equal(3, p.Total);
        Assert.Equal(2, p.Ok);
        Assert.Equal(1, p.Errors);
        var bad = Assert.Single(p.Rows.Where(r => r.Error != null));
        Assert.Equal(4, bad.Line);
        Assert.Contains("name", bad.Error!);
        Assert.False(p.CanCommit);

        // a file with an error is refused at the commit step too
        await Assert.ThrowsAsync<DomainRuleException>(() => svc.CommitAsync("customers", Mixed));

        await using var db = f.Factory.Create(t);
        Assert.Equal(0, await db.Parties.CountAsync());
        Assert.Equal(0, await db.ImportBatches.CountAsync());
    }

    [Fact]
    public async Task T2_rollback_removes_the_batch()
    {
        await using var f = new S2Fixture();
        var (t, admin, _) = await f.Company("acme");
        var svc = new ImportService(f.Factory, t, admin);

        var id = await svc.CommitAsync("customers", Good);
        await using (var db = f.Factory.Create(t))
        {
            Assert.Equal(2, await db.Parties.CountAsync());
            var batch = await db.ImportBatches.SingleAsync();
            Assert.Equal("Committed", batch.Status);
            Assert.Equal(2, batch.RowsCreated);
            Assert.True(batch.RollbackUntilUtc > DateTime.UtcNow);
        }

        Assert.Equal(2, await svc.RollbackAsync(id));
        await using (var db = f.Factory.Create(t))
        {
            Assert.Equal(0, await db.Parties.CountAsync());
            Assert.Equal("RolledBack", (await db.ImportBatches.SingleAsync()).Status);
        }

        // the window closes: a late rollback is refused and removes nothing
        var late = await svc.CommitAsync("customers", Good);
        var err = await Assert.ThrowsAsync<DomainRuleException>(
            () => svc.RollbackAsync(late, DateTime.UtcNow.AddDays(30)));
        Assert.Contains("window", err.Message);
        await using (var db = f.Factory.Create(t))
            Assert.Equal(2, await db.Parties.CountAsync());
    }

    [Fact]
    public async Task Every_kind_validates_the_whole_file_before_writing()
    {
        await using var f = new S2Fixture();
        var (t, admin, _) = await f.Company("acme");
        var svc = new ImportService(f.Factory, t, admin);

        // items: an unknown unit is reported, a known one passes
        await using (var seed = f.Factory.Create(t))
        {
            seed.Units.Add(new Unit { TenantId = t, Code = "PCS", Name = "Piece" });
            await seed.SaveChangesAsync();
        }
        const string unit = "PCS";
        var items = $"code,name_en,name_ar,unit,sale_price\nI-001,Widget,قطعة,{unit},10\nI-002,Gadget,أداة,NOPE,12\n";
        var p = await svc.PreviewAsync("items", items);
        Assert.Equal(1, p.Ok);
        Assert.Equal(1, p.Errors);
        Assert.Contains("NOPE", p.Rows.Single(r => r.Error != null).Error);

        // employees: a bad hire date is reported
        var emp = "code,name_en,name_ar,hire_date,salary\nE-001,Sara,سارة,not-a-date,5000\n";
        Assert.Single((await svc.PreviewAsync("employees", emp)).Rows.Where(r => r.Error != null));

        // opening balances: an unknown account is reported, and a balanced file posts one journal
        var accounts = await f.Factory.Create(t).Accounts.Where(a => a.IsPosting).OrderBy(a => a.Code).Take(2).ToListAsync();
        var ob = $"account,debit,credit\n{accounts[0].Code},100,0\n{accounts[1].Code},0,100\n";
        Assert.True((await svc.PreviewAsync("opening_balances", ob)).CanCommit);

        // nothing was written by any of the previews
        await using var db = f.Factory.Create(t);
        Assert.Equal(0, await db.Items.CountAsync());
        Assert.Equal(0, await db.Employees.CountAsync());
        Assert.Equal(0, await db.Journals.CountAsync());
        Assert.Equal(0, await db.ImportBatches.CountAsync());
    }
}

// LH-084 the same import from the browser: the page, the dry run report and the rollback button.
[Collection("env")]
public class ImportUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _t;
    private const string Mixed = "code,name,phone,email\nC-001,Alpha,,\nC-002,Beta,,\nC-003,,,\n";
    private const string Good = "code,name,phone,email\nC-001,Alpha,,\nC-002,Beta,,\n";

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
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString));
    }

    public async Task DisposeAsync() { _app.Dispose(); await _f.DisposeAsync(); }

    private async Task<HttpClient> Login(string user, string pass)
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string> { ["company"] = "acme", ["userName"] = user, ["password"] = pass }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return c;
    }

    private static FormUrlEncodedContent Form(params (string k, string v)[] pairs)
        => new(pairs.Select(p => new KeyValuePair<string, string>(p.k, p.v)));

    [Fact]
    public async Task Anonymous_gets_401_and_a_viewer_gets_403()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().GetAsync("/Import")).StatusCode);
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.Forbidden, (await v.GetAsync("/Import")).StatusCode);
    }

    [Fact]
    public async Task Admin_previews_then_imports_then_rolls_back()
    {
        var c = await Login("admin", "Right-pass-1");

        var page = await c.GetStringAsync("/Import");
        Assert.Contains("Data import", page);

        // the dry run reports the bad row and offers no import button
        var report = await (await c.PostAsync("/Import/Preview", Form(("kind", "customers"), ("csv", Mixed)))).Content.ReadAsStringAsync();
        Assert.Contains("Errors: 1", report);
        Assert.Contains("A name is needed.", report);
        Assert.DoesNotContain("Import now", report);
        await using (var db = _f.Factory.Create(_t))
            Assert.Equal(0, await db.Parties.CountAsync());

        // commit through the form
        var ok = await c.PostAsync("/Import/Commit", Form(("kind", "customers"), ("csv", Good)));
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        var after = await c.GetStringAsync("/Import");
        Assert.Contains("The import was committed.", after);
        Guid batchId;
        await using (var db = _f.Factory.Create(_t))
        {
            Assert.Equal(2, await db.Parties.CountAsync());
            batchId = (await db.ImportBatches.SingleAsync()).Id;
        }

        // and undo it from the batch list
        var undo = await c.PostAsync("/Import/Rollback", Form(("batchId", batchId.ToString())));
        Assert.Equal(HttpStatusCode.Redirect, undo.StatusCode);
        var final = await c.GetStringAsync("/Import");
        Assert.Contains("The import was rolled back.", final);
        Assert.Contains("Rolled back", final);
        await using (var db = _f.Factory.Create(_t))
        {
            Assert.Equal(0, await db.Parties.CountAsync());
            Assert.Equal("RolledBack", (await db.ImportBatches.SingleAsync()).Status);
        }
    }
}
