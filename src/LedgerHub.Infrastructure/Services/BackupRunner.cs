using System.Globalization;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using LedgerHub.Domain.Platform;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>Where an encrypted backup goes. Neon's object storage is S3-compatible, path-style.</summary>
public interface IBackupStore
{
    Task<IReadOnlyList<string>> ListAsync(CancellationToken ct = default);
    Task PutAsync(string key, Stream content, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
}

public sealed class S3BackupStore : IBackupStore, IDisposable
{
    private readonly IAmazonS3 _s3;
    private readonly string _bucket;
    private readonly string _prefix;

    public S3BackupStore(string endpoint, string region, string accessKey, string secret, string bucket, string prefix = "backups/")
    {
        _s3 = new AmazonS3Client(new BasicAWSCredentials(accessKey, secret),
            new AmazonS3Config { ServiceURL = endpoint, ForcePathStyle = true, AuthenticationRegion = region });
        _bucket = bucket;
        _prefix = prefix;
    }

    public async Task<IReadOnlyList<string>> ListAsync(CancellationToken ct = default)
    {
        var res = await _s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = _bucket, Prefix = _prefix }, ct);
        return res.S3Objects.Select(o => o.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
    }

    public async Task PutAsync(string key, Stream content, CancellationToken ct = default) =>
        await _s3.PutObjectAsync(new PutObjectRequest { BucketName = _bucket, Key = key, InputStream = content, AutoCloseStream = false }, ct);

    public async Task DeleteAsync(string key, CancellationToken ct = default) =>
        await _s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = _bucket, Key = key }, ct);

    public void Dispose() => _s3.Dispose();
}

/// <summary>
/// LH-148: one nightly run is dump, encrypt, upload, prune, mark. The marker lives in the platform settings so a
/// restart or a redeploy does not take a second dump the same day.
/// </summary>
public sealed class BackupRunner
{
    public const string LastRunKey = "backup.last_run";
    private readonly string _cs;
    private readonly TenantDbFactory _f;
    private readonly IBackupStore _store;
    private readonly byte[] _key;
    private readonly int _keep;

    public BackupRunner(string connectionString, TenantDbFactory f, IBackupStore store, byte[] key, int keep = 7)
    {
        _cs = connectionString; _f = f; _store = store; _key = key; _keep = Math.Max(1, keep);
    }

    public async Task<BackupResult?> RunAsync(DateTime nowUtc, bool force = false, CancellationToken ct = default)
    {
        await using (var db = _f.Create(null, asAppRole: false))
        {
            var last = await db.PlatformSettings.AsNoTracking().Where(s => s.Key == LastRunKey).Select(s => s.Value).FirstOrDefaultAsync(ct);
            if (!force && DateTime.TryParse(last, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var l)
                && nowUtc - l < TimeSpan.FromHours(23))
                return null;
        }

        var name = $"ledgerhub-{nowUtc:yyyyMMdd-HHmmss}.dump.enc";
        var key = "backups/" + name;
        var plain = Path.GetTempFileName();
        var cipher = Path.GetTempFileName();
        try
        {
            BackupResult dumped;
            await using (var outPlain = File.Create(plain))
                dumped = await new LogicalBackupService(_cs).DumpAsync(outPlain, name, ct);
            await using (var inPlain = File.OpenRead(plain))
            await using (var outCipher = File.Create(cipher))
                await BackupCipher.EncryptAsync(_key, inPlain, outCipher, ct);
            var size = new FileInfo(cipher).Length;
            await using (var upload = File.OpenRead(cipher))
                await _store.PutAsync(key, upload, ct);

            var existing = await _store.ListAsync(ct);
            foreach (var old in existing.Take(Math.Max(0, existing.Count - _keep)))
                await _store.DeleteAsync(old, ct);

            await using (var db = _f.Create(null, asAppRole: false))
            {
                var row = await db.PlatformSettings.FirstOrDefaultAsync(s => s.Key == LastRunKey, ct);
                if (row == null) db.PlatformSettings.Add(new PlatformSetting { Key = LastRunKey, Value = nowUtc.ToString("O", CultureInfo.InvariantCulture) });
                else row.Value = nowUtc.ToString("O", CultureInfo.InvariantCulture);
                await db.SaveChangesAsync(ct);
            }
            return dumped with { FileName = name, Bytes = size };
        }
        finally
        {
            foreach (var p in new[] { plain, cipher }) { try { File.Delete(p); } catch (IOException) { } }
        }
    }
}
