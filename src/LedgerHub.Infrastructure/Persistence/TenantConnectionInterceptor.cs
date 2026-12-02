using System.Data.Common;
using LedgerHub.Application;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LedgerHub.Infrastructure.Persistence;

/// <summary>
/// Sets the Postgres session variable app.tenant_id on every opened connection so RLS policies apply.
/// Always sets it (empty when there is no tenant) so a pooled connection never leaks a previous tenant.
/// </summary>
public class TenantConnectionInterceptor : DbConnectionInterceptor
{
    private readonly ITenantContext _tenant;
    public TenantConnectionInterceptor(ITenantContext tenant) => _tenant = tenant;

    private void Apply(DbConnection c)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT set_config('app.tenant_id', @t, false)";
        var p = cmd.CreateParameter();
        p.ParameterName = "t";
        p.Value = _tenant.TenantId?.ToString() ?? "";
        cmd.Parameters.Add(p);
        cmd.ExecuteNonQuery();
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Apply(connection);

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT set_config('app.tenant_id', @t, false)";
        var p = cmd.CreateParameter();
        p.ParameterName = "t";
        p.Value = _tenant.TenantId?.ToString() ?? "";
        cmd.Parameters.Add(p);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
