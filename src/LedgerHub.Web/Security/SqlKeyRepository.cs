using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Npgsql;

namespace LedgerHub.Web.Security;

/// <summary>
/// LH-147: the data protection key ring lives in the database instead of the container filesystem.
/// Render's free instances lose their filesystem on every spin-down, restart and redeploy, so a key ring on
/// disk means every wake-up mints new keys and signs everybody out.
/// </summary>
public sealed class SqlKeyRepository : IXmlRepository
{
    private readonly string _cs;

    public SqlKeyRepository(string connectionString) => _cs = connectionString;

    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(_cs);
        c.Open();
        // Created on first use rather than in a migration: the key ring must exist before the first sign-in,
        // even on a database that has not been migrated yet. No "already done" cache, because one process can
        // serve more than one database (tests, staging, production).
        using var ddl = c.CreateCommand();
        ddl.CommandText = """
            create table if not exists data_protection_keys (
                friendly_name text primary key,
                xml text not null,
                created_utc timestamptz not null default now())
            """;
        ddl.ExecuteNonQuery();
        return c;
    }

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        var keys = new List<XElement>();
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "select xml from data_protection_keys order by created_utc";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            // A row that cannot be read must not stop the app from loading the keys that can.
            try { keys.Add(XElement.Parse(r.GetString(0))); }
            catch (System.Xml.XmlException) { }
        }
        return keys;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            insert into data_protection_keys (friendly_name, xml) values (@n, @x)
            on conflict (friendly_name) do update set xml = excluded.xml
            """;
        cmd.Parameters.AddWithValue("n", friendlyName);
        cmd.Parameters.AddWithValue("x", element.ToString(SaveOptions.DisableFormatting));
        cmd.ExecuteNonQuery();
    }
}
