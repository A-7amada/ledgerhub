using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LedgerHub.Tests;

/// <summary>Creates a throw-away database on the test server (LEDGERHUB_TEST_PG, default local port 5433).</summary>
public sealed class TestDb : IAsyncDisposable
{
    private readonly string _admin;
    public string Name { get; } = "lh_test_" + Guid.NewGuid().ToString("N")[..12];
    public string ConnectionString { get; }

    public TestDb()
    {
        _admin = Environment.GetEnvironmentVariable("LEDGERHUB_TEST_PG")
                 ?? "Host=localhost;Port=5433;Username=postgres;Database=postgres";
        ConnectionString = new NpgsqlConnectionStringBuilder(_admin) { Database = Name }.ConnectionString;
        using var c = new NpgsqlConnection(_admin);
        c.Open();
        using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{Name}\" ENCODING 'UTF8' LC_COLLATE 'C' LC_CTYPE 'C' TEMPLATE template0", c);
        cmd.ExecuteNonQuery();
    }

    public AppDbContext NewContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).UseSnakeCaseNamingConvention().Options);

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await using var c = new NpgsqlConnection(_admin);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{Name}\" WITH (FORCE)", c);
        await cmd.ExecuteNonQueryAsync();
    }
}
