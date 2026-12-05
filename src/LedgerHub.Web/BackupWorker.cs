using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;

namespace LedgerHub.Web;

/// <summary>
/// LH-148: takes the nightly backup. Off unless the bucket and the encryption key are configured, so a
/// deployment without them simply does not run backups instead of failing to start.
/// </summary>
public sealed class BackupWorker : BackgroundService
{
    private readonly string _cs;
    private readonly TenantDbFactory _f;
    private readonly ILogger<BackupWorker> _log;
    private readonly TimeSpan _every = TimeSpan.FromHours(1);

    public BackupWorker(string connectionString, TenantDbFactory f, ILogger<BackupWorker> log)
    {
        _cs = connectionString; _f = f; _log = log;
    }

    public static bool Configured() =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_ENDPOINT"))
        && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_BUCKET"))
        && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_KEY_ID"))
        && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_SECRET"))
        && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_KEY"));

    private BackupRunner Runner()
    {
        var store = new S3BackupStore(
            Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_ENDPOINT")!,
            Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_REGION") ?? "us-east-2",
            Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_KEY_ID")!,
            Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_SECRET")!,
            Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_BUCKET")!);
        var key = Convert.FromBase64String(Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_KEY")!);
        var keep = int.TryParse(Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_KEEP"), out var k) ? k : 7;
        return new BackupRunner(_cs, _f, store, key, keep);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Configured()) { _log.LogInformation("backup: not configured, staying off"); return; }
        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var store = new S3BackupStore(
                    Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_ENDPOINT")!,
                    Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_REGION") ?? "us-east-2",
                    Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_KEY_ID")!,
                    Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_SECRET")!,
                    Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_BUCKET")!);
                var key = Convert.FromBase64String(Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_KEY")!);
                var keep = int.TryParse(Environment.GetEnvironmentVariable("LEDGERHUB_BACKUP_KEEP"), out var k) ? k : 7;
                var result = await new BackupRunner(_cs, _f, store, key, keep).RunAsync(DateTime.UtcNow, ct: stoppingToken);
                if (result == null) _log.LogInformation("backup: already taken in the last 23 hours, nothing to do");
                else _log.LogInformation("backup: {File} with {Tables} tables, {Rows} rows, {Bytes} bytes uploaded", result.FileName, result.Tables, result.Rows, result.Bytes);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "backup: the run failed");
            }
            await Task.Delay(_every, stoppingToken);
        }
    }
}
