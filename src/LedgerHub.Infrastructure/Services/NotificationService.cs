using LedgerHub.Domain.Master;
using LedgerHub.Domain.Notify;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>
/// LH-071 notifications centre. Every message is stored in-app in both languages, and the email and WhatsApp
/// channels follow the user's preference. Neither provider is configured on the free tier yet, so a chosen
/// channel is recorded as Pending with the reason instead of pretending it went out.
/// </summary>
public class NotificationService : TenantService
{
    public NotificationService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    /// <summary>Template code to (title EN, title AR, body EN, body AR). Bodies take {0}, {1} ... arguments.</summary>
    public static readonly IReadOnlyDictionary<string, (string TitleEn, string TitleAr, string BodyEn, string BodyAr)> Templates =
        new Dictionary<string, (string, string, string, string)>
        {
            ["approval.submitted"] = ("Approval needed: {0}", "مطلوب موافقة: {0}",
                "A {0} for {1:N2} is waiting for your approval.", "{0} بمبلغ {1:N2} في انتظار موافقتك."),
            ["approval.decided"] = ("Your {0} was {1}", "تم {1} طلبك: {0}",
                "The {0} you submitted was {1}.", "الطلب {0} الذي قدمته تم {1}."),
            ["leave.submitted"] = ("Leave request sent", "تم إرسال طلب الإجازة",
                "Your leave request for {0:N1} day(s) from {1:yyyy-MM-dd} is waiting for approval.",
                "طلب إجازتك لمدة {0:N1} يوم من {1:yyyy-MM-dd} في انتظار الموافقة."),
            ["test.message"] = ("Test notification", "إشعار تجريبي",
                "This is a test message from LedgerHub, sent to the channels you chose.", "هذه رسالة تجريبية من LedgerHub أُرسلت إلى القنوات التي اخترتها."),
            ["payslip.ready"] = ("Payslip ready for {0}", "قسيمة الراتب جاهزة لشهر {0}",
                "Your payslip for {0} is ready on the portal.", "قسيمة راتبك لشهر {0} جاهزة على البوابة."),
        };

    public async Task<NotificationPreference> PrefAsync(Guid userId)
    {
        await using var db = Db();
        var p = await db.NotificationPreferences.FirstOrDefaultAsync(x => x.UserId == userId);
        if (p != null) return p;
        p = new NotificationPreference { TenantId = TenantId, UserId = userId };
        db.NotificationPreferences.Add(p);
        await db.SaveChangesAsync();
        return p;
    }

    public async Task<NotificationPreference> SavePrefAsync(Guid userId, bool email, bool whatsapp, string? number, string language)
    {
        if (language != "en" && language != "ar") throw new DomainRuleException("Language must be en or ar.");
        await using var db = Db();
        var p = await db.NotificationPreferences.FirstOrDefaultAsync(x => x.UserId == userId);
        if (p == null) { p = new NotificationPreference { TenantId = TenantId, UserId = userId }; db.NotificationPreferences.Add(p); }
        p.EmailEnabled = email;
        p.WhatsAppEnabled = whatsapp;
        p.WhatsAppNumber = string.IsNullOrWhiteSpace(number) ? null : number.Trim();
        p.Language = language;
        if (p.WhatsAppEnabled && string.IsNullOrWhiteSpace(p.WhatsAppNumber))
            throw new DomainRuleException("A WhatsApp number is needed before WhatsApp notifications can be turned on.");
        await db.SaveChangesAsync();
        return p;
    }

    /// <summary>Writes the in-app notification and one delivery row per channel the preference allows.</summary>
    public async Task<Notification> NotifyAsync(Guid userId, string template, string? linkUrl = null, params object?[] args)
    {
        if (!Templates.TryGetValue(template, out var tpl)) throw new DomainRuleException($"Unknown notification template '{template}'.");
        await using var db = Db();
        var pref = await db.NotificationPreferences.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId)
                   ?? new NotificationPreference { TenantId = TenantId, UserId = userId, EmailEnabled = true };
        var now = DateTime.UtcNow;
        var n = new Notification
        {
            TenantId = TenantId, UserId = userId, TemplateCode = template, LinkUrl = linkUrl, CreatedUtc = now,
            TitleEn = string.Format(tpl.TitleEn, args), TitleAr = string.Format(tpl.TitleAr, args),
            BodyEn = string.Format(tpl.BodyEn, args), BodyAr = string.Format(tpl.BodyAr, args),
        };
        db.Notifications.Add(n);
        db.NotificationDeliveries.Add(new NotificationDelivery { TenantId = TenantId, NotificationId = n.Id, UserId = userId, Channel = "inapp", Status = "Sent", CreatedUtc = now });

        if (pref.EmailEnabled)
            db.NotificationDeliveries.Add(new NotificationDelivery { TenantId = TenantId, NotificationId = n.Id, UserId = userId, Channel = "email", Status = "Pending", Detail = "No email provider is configured yet.", CreatedUtc = now });
        else
            db.NotificationDeliveries.Add(new NotificationDelivery { TenantId = TenantId, NotificationId = n.Id, UserId = userId, Channel = "email", Status = "Skipped", Detail = "Turned off in preferences.", CreatedUtc = now });

        if (!pref.WhatsAppEnabled)
            db.NotificationDeliveries.Add(new NotificationDelivery { TenantId = TenantId, NotificationId = n.Id, UserId = userId, Channel = "whatsapp", Status = "Skipped", Detail = "Turned off in preferences.", CreatedUtc = now });
        else if (string.IsNullOrWhiteSpace(pref.WhatsAppNumber))
            db.NotificationDeliveries.Add(new NotificationDelivery { TenantId = TenantId, NotificationId = n.Id, UserId = userId, Channel = "whatsapp", Status = "Skipped", Detail = "No WhatsApp number on file.", CreatedUtc = now });
        else
            db.NotificationDeliveries.Add(new NotificationDelivery { TenantId = TenantId, NotificationId = n.Id, UserId = userId, Channel = "whatsapp", Status = "Pending", Detail = "No WhatsApp provider is configured yet (see LH-072).", CreatedUtc = now });

        await db.SaveChangesAsync();
        return n;
    }

    public async Task<IReadOnlyList<Notification>> MineAsync(Guid userId, int take = 50)
    {
        await using var db = Db();
        return await db.Notifications.AsNoTracking().Where(x => x.UserId == userId)
            .OrderByDescending(x => x.CreatedUtc).Take(take).ToListAsync();
    }

    public async Task<IReadOnlyList<NotificationDelivery>> MyDeliveriesAsync(Guid userId, int take = 50)
    {
        await using var db = Db();
        return await db.NotificationDeliveries.AsNoTracking().Where(x => x.UserId == userId)
            .OrderByDescending(x => x.CreatedUtc).Take(take).ToListAsync();
    }

    public async Task<int> UnreadCountAsync(Guid userId)
    {
        await using var db = Db();
        return await db.Notifications.CountAsync(x => x.UserId == userId && x.ReadUtc == null);
    }

    public async Task MarkReadAsync(Guid userId, Guid id)
    {
        await using var db = Db();
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId)
                ?? throw new DomainRuleException("Notification not found.");
        n.ReadUtc ??= DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task<int> MarkAllReadAsync(Guid userId)
    {
        await using var db = Db();
        var rows = await db.Notifications.Where(x => x.UserId == userId && x.ReadUtc == null).ToListAsync();
        foreach (var r in rows) r.ReadUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return rows.Count;
    }
}
