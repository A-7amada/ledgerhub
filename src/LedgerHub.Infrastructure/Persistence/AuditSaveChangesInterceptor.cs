using System.Text.Json;
using LedgerHub.Application;
using LedgerHub.Domain.Audit;
using LedgerHub.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LedgerHub.Infrastructure.Persistence;

/// <summary>LH-015: writes create/update/delete audit rows (with before/after) for tenant-owned entities.</summary>
public class AuditSaveChangesInterceptor : SaveChangesInterceptor
{
    private static readonly HashSet<string> Secret = new() { "PasswordHash", "TotpSecret" };
    private readonly ITenantContext _ctx;
    public AuditSaveChangesInterceptor(ITenantContext ctx) => _ctx = ctx;

    public override InterceptionResult<int> SavingChanges(DbContextEventData e, InterceptionResult<int> r)
    { Add(e.Context); return r; }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData e,
        InterceptionResult<int> r, CancellationToken ct = default)
    { Add(e.Context); return ValueTask.FromResult(r); }

    private void Add(DbContext? db)
    {
        if (db == null) return;
        var entries = db.ChangeTracker.Entries()
            .Where(x => x.Entity is ITenantOwned and not AuditEntry
                        && x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();
        foreach (var x in entries)
        {
            var t = (ITenantOwned)x.Entity;
            var tenantId = t.TenantId != Guid.Empty ? t.TenantId : _ctx.TenantId ?? Guid.Empty;
            string? before = null, after = null;
            if (x.State != EntityState.Added) before = Json(x, original: true);
            if (x.State != EntityState.Deleted) after = Json(x, original: false);
            db.Set<AuditEntry>().Add(new AuditEntry
            {
                TenantId = tenantId,
                UserId = _ctx.UserId,
                Action = x.State switch { EntityState.Added => "create", EntityState.Modified => "update", _ => "delete" },
                Entity = x.Metadata.ClrType.Name,
                EntityId = x.Properties.FirstOrDefault(p => p.Metadata.IsPrimaryKey())?.CurrentValue?.ToString(),
                Before = before,
                After = after
            });
        }
    }

    private static string Json(EntityEntry x, bool original)
    {
        var d = new Dictionary<string, object?>();
        foreach (var p in x.Properties.Where(p => !Secret.Contains(p.Metadata.Name)))
            d[p.Metadata.Name] = original ? p.OriginalValue : p.CurrentValue;
        return JsonSerializer.Serialize(d);
    }
}
