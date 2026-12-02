using LedgerHub.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace LedgerHub.Tests;

// LH-010. Queries run as the non-owner role ledgerhub_app, as the app does in production.
public class RlsTests
{
    private static async Task<(TestDb db, Guid a, Guid b)> Seed()
    {
        var t = new TestDb();
        await using (var owner = t.NewContext())
        {
            await owner.Database.MigrateAsync();
            var a = new Tenant { Name = "A", ShortName = "a" };
            var b = new Tenant { Name = "B", ShortName = "b" };
            owner.Tenants.AddRange(a, b);
            await owner.SaveChangesAsync();
            await owner.Database.ExecuteSqlRawAsync("RESET app.tenant_id");
            // Owner bypasses nothing under FORCE RLS, so seed through the policy per tenant.
            foreach (var (tid, code) in new[] { (a.Id, "A1"), (b.Id, "B1") })
            {
                await using var c = new NpgsqlConnection(t.ConnectionString);
                await c.OpenAsync();
                await using var cmd = new NpgsqlCommand(
                    $"SELECT set_config('app.tenant_id','{tid}',false); " +
                    $"INSERT INTO cost_centres(id,tenant_id,code,name_ar,name_en,is_active) VALUES (gen_random_uuid(),'{tid}','{code}','x','x',true)", c);
                await cmd.ExecuteNonQueryAsync();
            }
            return (t, a.Id, b.Id);
        }
    }

    private static async Task<NpgsqlConnection> AppConn(TestDb t, Guid? tenant)
    {
        var c = new NpgsqlConnection(t.ConnectionString);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            $"SET ROLE ledgerhub_app; SELECT set_config('app.tenant_id','{tenant?.ToString() ?? ""}',false)", c);
        await cmd.ExecuteNonQueryAsync();
        return c;
    }

    private static async Task<List<string>> Codes(NpgsqlConnection c)
    {
        var l = new List<string>();
        await using var cmd = new NpgsqlCommand("SELECT code FROM cost_centres ORDER BY code", c);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) l.Add(r.GetString(0));
        return l;
    }

    [Fact]
    public async Task T1_tenant_A_cannot_read_tenant_B()
    {
        var (t, a, _) = await Seed();
        await using var _t = t;
        await using var c = await AppConn(t, a);
        Assert.Equal(new[] { "A1" }, await Codes(c));
    }

    [Fact]
    public async Task T2_no_tenant_context_returns_no_rows()
    {
        var (t, _, _) = await Seed();
        await using var _t = t;
        await using var c = await AppConn(t, null);
        Assert.Empty(await Codes(c));
    }

    [Fact]
    public async Task T3_insert_with_another_tenant_id_is_rejected()
    {
        var (t, a, b) = await Seed();
        await using var _t = t;
        await using var c = await AppConn(t, a);
        await using var cmd = new NpgsqlCommand(
            $"INSERT INTO cost_centres(id,tenant_id,code,name_ar,name_en,is_active) VALUES (gen_random_uuid(),'{b}','EVIL','x','x',true)", c);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Equal("42501", ex.SqlState);
    }

    [Fact]
    public async Task Every_tenant_table_has_a_policy()
    {
        var (t, _, _) = await Seed();
        await using var _t = t;
        await using var c = new NpgsqlConnection(t.ConnectionString);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            @"SELECT c.relname FROM pg_class c JOIN pg_attribute a ON a.attrelid=c.oid AND a.attname='tenant_id' AND NOT a.attisdropped
              WHERE c.relkind='r' AND c.relnamespace='public'::regnamespace
              AND NOT (c.relrowsecurity AND c.relforcerowsecurity AND EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid=c.oid))", c);
        await using var r = await cmd.ExecuteReaderAsync();
        var missing = new List<string>();
        while (await r.ReadAsync()) missing.Add(r.GetString(0));
        Assert.Empty(missing);
    }
}
