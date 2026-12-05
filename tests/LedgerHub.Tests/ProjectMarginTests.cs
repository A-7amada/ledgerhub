using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-098: project margin = invoice revenue on the project, less the labour the payroll split puts on it and the stock issued to it.
public class ProjectMarginTests
{
    private static readonly DateOnly D = new(2026, 12, 10);

    private static async Task<(S4Fixture f, Guid t, Guid project, Guid empty)> Setup()
    {
        var f = new S4Fixture(); var (t, admin, _) = await f.Company();
        var boss = await f.User(t, "boss", null);
        var ps = new ProjectService(f.Factory, t);
        var p = await ps.AddAsync("PRJ-M", "Margin project");
        var empty = await ps.AddAsync("PRJ-E", "Empty project");

        var cust = (await new PartyService(f.Factory, t).AddAsync("Customer", "C1", "Cust", "123456789", 0, 30)).Party;
        var items = new ItemService(f.Factory, t);
        var u = await items.AddUnitAsync("PC", "Piece");
        var item = await items.AddItemAsync("I1", "صنف", "Item", u.Id, null);
        var inv = new InventoryService(f.Factory, t);
        var wh = await inv.AddWarehouseAsync("W1", "Main");
        await inv.ReceiveAsync(item.Id, wh.Id, D, 10, 200m);
        await inv.IssueAsync(item.Id, wh.Id, D, 10, "to project", p.Id);

        var s = new SalesService(f.Factory, t);
        var draft = await s.CreateDraftAsync(cust.Id, D, new[] { new InvoiceLineInput("work", 1, 10000, 0, 0m) }, "EGP", p.Id);
        await s.SubmitAsync(draft.Id, admin);

        var es = f.Emp(t);
        var e1 = await es.AddAsync("E1", "أ", "A", null, null, new DateOnly(2026, 1, 1), 9000m);
        await ps.AssignAsync(p.Id, e1.Id, new DateOnly(2026, 12, 1), null, 60m);
        var pay = new PayrollService(f.Factory, t);
        var run = await pay.PrepareAsync(2026, 12, admin);
        await pay.ApproveAsync(run.Id, boss);
        return (f, t, p.Id, empty.Id);
    }

    [Fact]
    public async Task T1_margin_matches_the_hand_calculation()
    {
        var (f, t, project, empty) = await Setup(); await using var _f = f;
        await using var db = f.Factory.Create(t);
        var line = await db.PayrollLines.FirstAsync();
        var labour = Money.Round((line.Gross + line.EmployerInsurance) * 0.60m);
        var rows = await new ProjectMarginService(f.Factory, t).ReportAsync(2026, 12, 2026, 12);
        var row = rows.Single(r => r.ProjectId == project);
        Assert.Equal(10000m, row.Revenue);
        Assert.Equal(2000m, row.Stock);
        Assert.Equal(labour, row.Labour);
        Assert.Equal(10000m - labour - 2000m, row.Margin);
        Assert.Equal(Money.Round(row.Margin / 10000m * 100m), row.MarginPct);
    }

    [Fact]
    public async Task T2_empty_project_shows_zeroes()
    {
        var (f, t, _, empty) = await Setup(); await using var _f = f;
        var rows = await new ProjectMarginService(f.Factory, t).ReportAsync(2026, 12, 2026, 12);
        var row = rows.Single(r => r.ProjectId == empty);
        Assert.Equal(0m, row.Revenue); Assert.Equal(0m, row.Labour); Assert.Equal(0m, row.Stock);
        Assert.Equal(0m, row.Margin); Assert.Equal(0m, row.MarginPct);
    }
}
