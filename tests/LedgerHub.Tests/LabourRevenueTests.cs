using LedgerHub.Domain.Finance;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-075
public class LabourRevenueTests
{
    private static async Task<(S4Fixture f, Guid t, Guid p1, Guid p2, Guid cc, decimal labour)> Setup()
    {
        var f = new S4Fixture(); var (t, admin, _) = await f.Company();
        var boss = await f.User(t, "boss", null);
        var es = f.Emp(t);
        var e1 = await es.AddAsync("E1", "أ", "A", null, null, new DateOnly(2026, 1, 1), 9000m);
        var pay = new PayrollService(f.Factory, t);
        var run = await pay.PrepareAsync(2026, 12, admin);
        await pay.ApproveAsync(run.Id, boss);

        var cc = (await new OrganizationService(f.Factory, t).AddCostCentreAsync("CC1", "مركز", "Centre one")).Id;
        var ps = new ProjectService(f.Factory, t);
        var p1 = await ps.AddAsync("P1", "Project one", null, cc);
        var p2 = await ps.AddAsync("P2", "Project two");
        await ps.AssignAsync(p1.Id, e1.Id, new DateOnly(2026, 12, 1), null, 100m);

        var sales = new SalesService(f.Factory, t);
        var customer = Guid.NewGuid();
        var mgrRole = await f.Role(t, "Manager"); var mgr = await f.User(t, "mgr", mgrRole);
        await new ApprovalService(f.Factory, t).AddChainAsync("sales_invoice", 1000, null, (1, mgrRole, null));
        var posted = await sales.CreateDraftAsync(customer, new DateOnly(2026, 12, 10), new[] { new InvoiceLineInput("Work", 1, 10000m, 0m, 14m) }, "EGP", p1.Id);
        var submitted = await sales.SubmitAsync(posted.Id, admin);
        if (submitted.Status == "PendingApproval")
            await new ApprovalService(f.Factory, t).ApproveAsync(submitted.ApprovalRequestId!.Value, mgr);
        await sales.PostApprovedAsync(posted.Id);
        await sales.CreateDraftAsync(customer, new DateOnly(2026, 12, 11), new[] { new InvoiceLineInput("Draft", 1, 5000m, 0m, 14m) }, "EGP", p1.Id);

        decimal labour;
        await using (var db = f.Factory.Create(t))
        {
            var lines = await db.PayrollLines.Where(l => l.RunId == run.Id && l.EmployeeId == e1.Id).ToListAsync();
            labour = lines.Sum(l => l.Gross + l.EmployerInsurance);
        }
        return (f, t, p1.Id, p2.Id, cc, labour);
    }

    [Fact]
    public async Task T1_a_sample_project_margin_and_its_cost_centre()
    {
        var (f, t, _, _, _, labour) = await Setup(); await using var _ = f;
        var svc = new LabourRevenueService(f.Factory, t);
        var from = new DateOnly(2026, 12, 1); var to = new DateOnly(2026, 12, 31);

        var row = (await svc.ByProjectAsync(from, to)).Single(r => r.Code == "P1");
        Assert.Equal(10000m, row.Revenue);
        Assert.Equal(Money.Round(labour), row.Labour);
        Assert.Equal(Money.Round(10000m - labour), row.Margin);
        Assert.Equal(Money.Round((10000m - labour) / 10000m * 100m), row.MarginPct);

        var centre = (await svc.ByCostCentreAsync(from, to)).Single(r => r.Code == "CC1");
        Assert.Equal(row.Revenue, centre.Revenue);
        Assert.Equal(row.Labour, centre.Labour);
        Assert.Equal(row.Margin, centre.Margin);
    }

    [Fact]
    public async Task T2_the_cost_centre_roll_up_adds_up()
    {
        var (f, t, _, _, _, _) = await Setup(); await using var _ = f;
        var svc = new LabourRevenueService(f.Factory, t);
        var from = new DateOnly(2026, 12, 1); var to = new DateOnly(2026, 12, 31);

        var byProject = await svc.ByProjectAsync(from, to);
        var byCentre = await svc.ByCostCentreAsync(from, to);

        Assert.Equal(byProject.Sum(r => r.Revenue), byCentre.Sum(r => r.Revenue));
        Assert.Equal(byProject.Sum(r => r.Labour), byCentre.Sum(r => r.Labour));
        Assert.Contains(byCentre, r => r.Code == "UNASSIGNED");
        Assert.Contains(byCentre, r => r.Code == "CC1");
        Assert.All(byCentre, r => Assert.Equal(r.Revenue - r.Labour, r.Margin));
    }

    [Fact]
    public async Task T3_labour_comes_from_the_payroll_split_and_revenue_from_posted_invoices()
    {
        var (f, t, p1, _, _, labour) = await Setup(); await using var _ = f;
        var svc = new LabourRevenueService(f.Factory, t);
        var from = new DateOnly(2026, 12, 1); var to = new DateOnly(2026, 12, 31);

        var row = (await svc.ByProjectAsync(from, to)).Single(r => r.Code == "P1");
        await using var db = f.Factory.Create(t);
        var posted = await db.SalesInvoices.Where(i => i.ProjectId == p1 && i.Status == "Posted").SumAsync(i => i.Net);
        Assert.Equal(Money.Round(posted), row.Revenue);
        Assert.Equal(10000m, row.Revenue);
        Assert.Equal(Money.Round(labour), row.Labour);
    }
}
