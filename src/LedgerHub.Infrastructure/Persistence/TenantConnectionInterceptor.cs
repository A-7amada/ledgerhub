using System.Data.Common;
using LedgerHub.Application;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LedgerHub.Infrastructure.Persistence;

/// <summary>
/// On every opened connection: optionally SET ROLE ledgerhub_app (non-owner, so RLS and append-only grants apply)
/// and set the Postgres session variable app.tenant_id. Always set (empty when no tenant) so a pooled
/// connection never leaks a previous tenant.
/// </summary>
public class TenantConnectionInterceptor : DbConnectionInterceptor
{
    private readonly ITenantContext _tenant;
    private readonly bool _asAppRole;

    public TenantConnectionInterceptor(ITenantContext tenant, bool asAppRole = true)
    {
        _tenant = tenant;
        _asAppRole = asAppRole;
    }

    private DbCommand Build(DbConnection c)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = (_asAppRole ? "SET ROLE ledgerhub_app; " : "RESET ROLE; ")
                          + "SELECT set_config('app.tenant_id', @t, false), set_config('app.user_id', @u, false)";
        void P(string n, string v)
        {
            var p = cmd.CreateParameter(); p.ParameterName = n; p.Value = v; cmd.Parameters.Add(p);
        }
        P("t", _tenant.TenantId?.ToString() ?? "");
        P("u", _tenant.UserId?.ToString() ?? "");
        return cmd;
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var cmd = Build(connection);
        cmd.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await using var cmd = Build(connection);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
