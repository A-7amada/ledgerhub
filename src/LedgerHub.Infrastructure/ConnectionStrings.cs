using Npgsql;

namespace LedgerHub.Infrastructure;

public static class ConnectionStrings
{
    /// <summary>Accepts a normal Npgsql string or a postgres:// URL (as Neon gives it).</summary>
    public static string Normalize(string cs)
    {
        if (!cs.StartsWith("postgres://") && !cs.StartsWith("postgresql://")) return cs;
        var u = new Uri(cs);
        var info = u.UserInfo.Split(':', 2);
        var b = new NpgsqlConnectionStringBuilder
        {
            Host = u.Host,
            Port = u.Port > 0 ? u.Port : 5432,
            Username = Uri.UnescapeDataString(info[0]),
            Password = info.Length > 1 ? Uri.UnescapeDataString(info[1]) : null,
            Database = u.AbsolutePath.TrimStart('/'),
            SslMode = SslMode.Require
        };
        return b.ConnectionString;
    }
}
