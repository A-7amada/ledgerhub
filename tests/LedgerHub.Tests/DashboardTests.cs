using LedgerHub.Domain.Finance;
using LedgerHub.Infrastructure.Services;
using Xunit;

namespace LedgerHub.Tests;

// LH-073
public class DashboardTests
{
    [Fact]
    public async Task T1_the_money_cards_tie_to_the_reports()
    {
        var f = new S2Fixture(); await using var _ = f;
        var (t, _, _) = await f.Company();
        var dash = new DashboardService(f.Factory, t);

        // Revenue 10,000 and expense 4,000 through the ledger, and one posted invoice of 11,400 that nothing has been received against.
        var ledger = new LedgerService(f.Factory, t);
        await ledger.PostAsync(new DateOnly(2026, 6, 10), "Sale",
            new[] { new PostingLine("1000", 10000m, 0), new PostingLine("4000", 0, 10000m) });
        await ledger.PostAsync(new DateOnly(2026, 6, 12), "Rent",
            new[] { new PostingLine("5100", 4000m, 0), new PostingLine("1000", 0, 4000m) });
        await using (var db = f.Factory.Create(t))
        {
            db.SalesInvoices.Add(new LedgerHub.Domain.Ledger.SalesInvoice
            { TenantId = t, Number = "INV-1", CustomerId = Guid.NewGuid(), Date = new DateOnly(2026, 6, 10),
              Net = 10000m, Tax = 1400m, Total = 11400m, Status = "Posted" });
            await db.SaveChangesAsync();
        }

        var start = new DateOnly(2026, 6, 1); var end = new DateOnly(2026, 6, 30);
        var money = await dash.MoneyAsync(start, end);
        var (revenue, expenses, net) = await new ReportService(f.Factory, t).IncomeStatementAsync(start, end);

        Assert.Equal(revenue, money.Revenue);
        Assert.Equal(expenses, money.Expenses);
        Assert.Equal(net, money.NetIncome);
        Assert.Equal(10000m, money.Revenue);
        Assert.Equal(4000m, money.Expenses);
        Assert.Equal(6000m, money.NetIncome);
        Assert.Equal(11400m, money.Receivables);
        Assert.Equal(0m, money.Payables);
    }

    [Fact]
    public async Task T1b_the_people_cards_count_the_company()
    {
        var f = new S2Fixture(); await using var _ = f;
        var (t, _, _) = await f.Company();
        var people = new DashboardService(f.Factory, t).PeopleAsync();
        var cards = await people;
        Assert.Equal(0, cards.Headcount);
        Assert.Equal(0, cards.LeaveAwaiting);
    }
}
