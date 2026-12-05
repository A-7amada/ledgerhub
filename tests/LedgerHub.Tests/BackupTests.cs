using System.Security.Cryptography;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace LedgerHub.Tests;

// LH-148: the logical dump is complete, framed safely, encrypted, and restores what it wrote.
public class BackupTests
{
    private static async Task<Dictionary<string, long>> CountsAsync(string cs)
    {
        var result = new Dictionary<string, long>();
        await using var c = new NpgsqlConnection(cs);
        await c.OpenAsync();
        foreach (var table in new[] { "tenants", "users", "roles", "accounts", "journals", "journal_lines" })
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = $"select count(*) from \"{table}\"";
            result[table] = (long)(await cmd.ExecuteScalarAsync())!;
        }
        return result;
    }

    [Fact]
    public async Task T1_a_dump_restores_the_same_rows_and_keeps_a_newline_inside_a_field()
    {
        await using var source = new S2Fixture();
        var (t, admin, _) = await source.Company("acme");
        var led = new LedgerService(source.Factory, t, admin);
        await led.PostAsync(new DateOnly(2026, 6, 1), "first line\nsecond line",
            new[] { new PostingLine("5100", 100m, 0), new PostingLine("1000", 0, 100m) });

        var before = await CountsAsync(source.Db.ConnectionString);
        using var dump = new MemoryStream();
        var result = await new LogicalBackupService(source.Db.ConnectionString).DumpAsync(dump, "test.dump");
        Assert.True(result.Tables > 10, "the dump should cover every table");
        Assert.True(result.Rows > 0);

        // A second database with the same schema is the restore target.
        await using var target = new S2Fixture();
        await target.Company("beta");
        dump.Position = 0;
        var restored = await new LogicalBackupService(target.Db.ConnectionString).RestoreAsync(dump);
        Assert.Equal(result.Tables, restored.Tables);

        var after = await CountsAsync(target.Db.ConnectionString);
        foreach (var table in before.Keys)
            Assert.Equal(before[table], after[table]);

        await using var db = target.Factory.Create(t);
        Assert.True(await db.Journals.AnyAsync(j => j.Description == "first line\nsecond line"));
    }

    [Fact]
    public async Task T2_the_backup_is_encrypted_and_only_the_right_key_reads_it()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var wrong = RandomNumberGenerator.GetBytes(32);
        var plain = System.Text.Encoding.UTF8.GetBytes(new string('x', 2_500_000) + "END");
        using var cipher = new MemoryStream();
        await BackupCipher.EncryptAsync(key, new MemoryStream(plain), cipher);
        Assert.True(cipher.Length > plain.Length);
        var raw = cipher.ToArray();
        Assert.DoesNotContain("END", System.Text.Encoding.UTF8.GetString(raw[^4096..]));

        cipher.Position = 0;
        using var back = new MemoryStream();
        await BackupCipher.DecryptAsync(key, cipher, back);
        Assert.Equal(plain, back.ToArray());

        cipher.Position = 0;
        await Assert.ThrowsAnyAsync<CryptographicException>(() => BackupCipher.DecryptAsync(wrong, cipher, new MemoryStream()));
    }
}
