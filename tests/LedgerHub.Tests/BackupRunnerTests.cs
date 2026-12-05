using System.Security.Cryptography;
using System.Text;
using LedgerHub.Infrastructure.Services;
using Xunit;

namespace LedgerHub.Tests;

// LH-148: the nightly run uploads an encrypted dump, marks itself, and prunes to the retention count.
public class BackupRunnerTests
{
    private sealed class FakeStore : IBackupStore
    {
        public Dictionary<string, byte[]> Objects { get; } = new();
        public Task<IReadOnlyList<string>> ListAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<string>>(Objects.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList());
        public async Task PutAsync(string key, Stream content, CancellationToken ct = default)
        {
            using var ms = new MemoryStream();
            await content.CopyToAsync(ms, ct);
            Objects[key] = ms.ToArray();
        }
        public Task DeleteAsync(string key, CancellationToken ct = default) { Objects.Remove(key); return Task.CompletedTask; }
    }

    [Fact]
    public async Task T3_a_run_uploads_an_encrypted_dump_and_marks_itself()
    {
        await using var f = new S2Fixture();
        await f.Company("acme");
        var key = RandomNumberGenerator.GetBytes(32);
        var store = new FakeStore();
        var runner = new BackupRunner(f.Db.ConnectionString, f.Factory, store, key);
        var now = new DateTime(2026, 12, 5, 2, 0, 0, DateTimeKind.Utc);

        var first = await runner.RunAsync(now);
        Assert.NotNull(first);
        Assert.True(first!.Tables > 10);
        Assert.Single(store.Objects);
        var stored = store.Objects.Single();
        Assert.StartsWith("backups/ledgerhub-20261205-020000", stored.Key);
        Assert.NotEmpty(stored.Value);

        // What was uploaded is the encrypted form: it decrypts to a framed dump with a trailer.
        using var plain = new MemoryStream();
        await BackupCipher.DecryptAsync(key, new MemoryStream(stored.Value), plain);
        var text = Encoding.UTF8.GetString(plain.ToArray());
        Assert.StartsWith("##TABLE ", text);
        Assert.EndsWith("##END\n", text);

        // A second run inside 23 hours does nothing; a forced run takes another dump.
        Assert.Null(await runner.RunAsync(now.AddHours(6)));
        Assert.NotNull(await runner.RunAsync(now.AddHours(6), force: true));
        Assert.Equal(2, store.Objects.Count);
    }

    [Fact]
    public async Task T4_retention_keeps_only_the_newest_count()
    {
        await using var f = new S2Fixture();
        await f.Company("acme");
        var store = new FakeStore();
        for (var i = 1; i <= 5; i++)
            store.Objects[$"backups/ledgerhub-2026110{i}-010000.dump.enc"] = new byte[] { 1 };

        var runner = new BackupRunner(f.Db.ConnectionString, f.Factory, store, RandomNumberGenerator.GetBytes(32), keep: 3);
        await runner.RunAsync(new DateTime(2026, 12, 5, 3, 0, 0, DateTimeKind.Utc), force: true);

        Assert.Equal(3, store.Objects.Count);
        Assert.DoesNotContain(store.Objects.Keys, k => k.Contains("20261101") || k.Contains("20261102") || k.Contains("20261103"));
        Assert.Contains(store.Objects.Keys, k => k.Contains("20261205-030000"));
    }
}
