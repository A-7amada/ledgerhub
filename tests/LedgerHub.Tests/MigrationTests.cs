using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-003 T1: migrate from an empty database.
public class MigrationTests
{
    [Fact]
    public async Task Migrations_apply_from_empty_database()
    {
        await using var t = new TestDb();
        await using var db = t.NewContext();
        await db.Database.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.True(await db.Tenants.CountAsync() == 0);
    }
}
