using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Infrastructure.Jobs;

/// <summary>
/// Registers every background job of the platform (spec §20).
///
/// Deployment flexibility (owner decision): jobs can run
/// - embedded inside the API host when <c>Jobs:RunInApi=true</c> (single-process mode),
/// - or in the dedicated RooyanEventHandler.Worker deployment for production scaling.
/// The same code runs in either place — one job instance per process, so never
/// enable BOTH against the same database unless you accept duplicate sends.
/// </summary>
public static class BackgroundJobsRegistration
{
    /// <summary>Adds invoice expiry/warning, reminders, notification and broadcast delivery workers.</summary>
    /// <param name="services">Target container.</param>
    public static IServiceCollection AddBackgroundJobs(this IServiceCollection services)
    {
        services.AddHostedService<InvoiceExpiryWorker>();
        services.AddHostedService<InvoiceWarningWorker>();
        services.AddHostedService<EventReminderWorker>();
        services.AddHostedService<NotificationDeliveryWorker>();
        services.AddHostedService<BroadcastDeliveryWorker>();
        return services;
    }
}

/// <summary>
/// Expires invoices whose time is up: releases reservations and queues the
/// InvoiceExpired notification (spec §20). Sweeps once per minute.
/// </summary>
public sealed class InvoiceExpiryWorker(IServiceScopeFactory scopes, ILogger<InvoiceExpiryWorker> logger)
    : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
                var now = DateTimeOffset.UtcNow;

                var due = await db.Invoices
                    .Where(i => (i.Status == InvoiceStatus.Active || i.Status == InvoiceStatus.WarningSent) &&
                                 i.ExpiresAt <= now)
                    .OrderBy(i => i.ExpiresAt)
                    .Take(100)
                    .ToListAsync(ct);

                foreach (var invoice in due)
                {
                    invoice.Status = InvoiceStatus.Expired;
                    invoice.ExpiredAt = now;

                    var reservation = await db.Reservations
                        .FirstOrDefaultAsync(r => r.InvoiceId == invoice.Id && r.Status == ReservationStatus.Active, ct);
                    if (reservation is not null)
                    {
                        reservation.Status = ReservationStatus.Expired;
                    }

                    db.Notifications.Add(new Notification
                    {
                        BotInstanceId = invoice.BotInstanceId,
                        NotificationKey = "InvoiceExpired",
                        RecipientScope = RecipientScopeType.User,
                        RecipientId = await db.Registrations
                            .Where(r => r.Id == invoice.RegistrationId)
                            .Select(r => r.BotUserId).FirstAsync(ct),
                        PayloadJson = """{"Amount":"0"}""",
                        ScheduledAt = now
                    });
                }

                if (due.Count > 0)
                {
                    await db.SaveChangesAsync(ct);
                    logger.LogInformation("Expired {Count} invoices", due.Count);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Invoice expiry sweep failed");
            }

            await Task.Delay(TimeSpan.FromMinutes(1), ct);
        }
    }
}

/// <summary>Sends exactly ONE expiration warning per active invoice at the configured threshold (spec §8.2).</summary>
public sealed class InvoiceWarningWorker(IServiceScopeFactory scopes, ILogger<InvoiceWarningWorker> logger)
    : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
                var now = DateTimeOffset.UtcNow;

                var candidates = await db.Invoices
                    .Where(i => i.Status == InvoiceStatus.Active && i.ExpiresAt > now)
                    .OrderBy(i => i.ExpiresAt)
                    .Take(200)
                    .ToListAsync(ct);

                foreach (var invoice in candidates)
                {
                    // Threshold default 15 min, overridable per bot via BotSetting.
                    var threshold = 15;
                    var setting = await db.BotSettings
                        .Where(s => s.BotInstanceId == invoice.BotInstanceId &&
                                    s.Key == "Invoice.ExpirationWarningInMinutes")
                        .Select(s => s.ValueJson)
                        .FirstOrDefaultAsync(ct);
                    if (int.TryParse(setting?.Trim('"'), out var parsed))
                    {
                        threshold = parsed;
                    }

                    if (now >= invoice.ExpiresAt.AddMinutes(-threshold))
                    {
                        invoice.Status = InvoiceStatus.WarningSent;
                        invoice.WarningSentAt = now;

                        db.Notifications.Add(new Notification
                        {
                            BotInstanceId = invoice.BotInstanceId,
                            NotificationKey = "InvoiceExpiring",
                            RecipientScope = RecipientScopeType.User,
                            RecipientId = await db.Registrations
                                .Where(r => r.Id == invoice.RegistrationId)
                                .Select(r => r.BotUserId).FirstAsync(ct),
                            PayloadJson = System.Text.Json.JsonSerializer.Serialize(new
                            {
                                MinutesLeft = (int)(invoice.ExpiresAt - now).TotalMinutes
                            }),
                            ScheduledAt = now
                        });
                    }
                }

                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Invoice warning sweep failed");
            }

            await Task.Delay(TimeSpan.FromSeconds(30), ct);
        }
    }
}

/// <summary>Queues EventReminder notifications for events starting within the reminder window.</summary>
public sealed class EventReminderWorker(IServiceScopeFactory scopes, ILogger<EventReminderWorker> logger)
    : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
                var now = DateTimeOffset.UtcNow;

                var events = await db.Events
                    .Where(e => e.Status == EventStatus.Active && e.StartsAtUtc != null &&
                                e.StartsAtUtc > now &&
                                e.StartsAtUtc < now.AddHours(24) &&
                                !db.Notifications.Any(n =>
                                    n.RecipientScope == RecipientScopeType.EventConfirmedParticipants &&
                                    n.RecipientId == e.Id &&
                                    n.NotificationKey == "EventReminder" &&
                                    n.Status != NotificationStatus.Failed))
                    .OrderBy(e => e.StartsAtUtc)
                    .Take(50)
                    .ToListAsync(ct);

                foreach (var @event in events)
                {
                    db.Notifications.Add(new Notification
                    {
                        BotInstanceId = @event.BotInstanceId,
                        NotificationKey = "EventReminder",
                        RecipientScope = RecipientScopeType.EventConfirmedParticipants,
                        RecipientId = @event.Id,
                        PayloadJson = System.Text.Json.JsonSerializer.Serialize(new
                        {
                            EventName = @event.Name,
                            DateText = @event.DateText,
                            TimeText = @event.TimeText,
                            LocationText = @event.LocationText
                        }),
                        ScheduledAt = now
                    });
                }

                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Event reminder sweep failed");
            }

            await Task.Delay(TimeSpan.FromHours(1), ct);
        }
    }
}

/// <summary>
/// Delivers queued notifications: resolves audiences per scope, renders templates,
/// flags definitive Telegram blocks on users (spec §12/§21). Polls every 10s.
/// </summary>
public sealed class NotificationDeliveryWorker(
    IServiceScopeFactory scopes,
    ILogger<NotificationDeliveryWorker> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
                var sender = scope.ServiceProvider.GetRequiredService<Telegram.TenantTelegramSender>();
                var renderer = scope.ServiceProvider.GetRequiredService<INotificationTemplateRenderer>();
                var now = DateTimeOffset.UtcNow;

                var batch = await db.Notifications
                    .Where(n => n.Status == NotificationStatus.Scheduled && n.ScheduledAt <= now)
                    .OrderBy(n => n.ScheduledAt)
                    .Take(50)
                    .ToListAsync(ct);

                foreach (var notification in batch)
                {
                    var recipients = await ResolveRecipientsAsync(db, notification, ct);
                    // Payloads may contain numbers OR strings — read as raw
                    // JsonElements and flatten to strings for the templates.
                    var raw = System.Text.Json.JsonSerializer
                        .Deserialize<Dictionary<string, System.Text.Json.JsonElement>>(
                            notification.PayloadJson) ?? [];
                    var placeholders = raw.ToDictionary(
                        kv => kv.Key,
                        kv => kv.Value.ValueKind == System.Text.Json.JsonValueKind.String
                            ? kv.Value.GetString() ?? string.Empty
                            : kv.Value.GetRawText());
                    var template = renderer.Render(notification.NotificationKey, "fa", placeholders);

                    var allDelivered = true;
                    foreach (var (botUserId, telegramUserId) in recipients.Take(500))
                    {
                        var delivered = await sender.SendTextAsync(
                            notification.BotInstanceId, telegramUserId, template, ct);

                        if (!delivered && botUserId is Guid uid)
                        {
                            var user = await db.BotUsers.FirstAsync(u => u.Id == uid, ct);
                            user.IsTelegramBlocked = true; // /start resets this (spec §21)
                        }

                        allDelivered &= delivered;
                    }

                    notification.Status = allDelivered
                        ? NotificationStatus.Sent
                        : NotificationStatus.Failed;
                    notification.SentAt = now;

                    await db.SaveChangesAsync(ct);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Notification delivery pass failed");
            }

            await Task.Delay(TimeSpan.FromSeconds(10), ct);
        }
    }

    private static async Task<List<(Guid? BotUserId, long TelegramUserId)>> ResolveRecipientsAsync(
        IAppDbContext db, Notification notification, CancellationToken ct)
    {
        return notification.RecipientScope switch
        {
            RecipientScopeType.User when notification.RecipientId is { } userId =>
                await db.BotUsers.Where(u => u.Id == userId && !u.IsAdminBlocked)
                    .Select(u => new ValueTuple<Guid?, long>((Guid?)u.Id, u.TelegramUserId))
                    .ToListAsync(ct),

            RecipientScopeType.AllAdmins =>
                await db.BotAdmins.Where(a => a.BotInstanceId == notification.BotInstanceId &&
                                              a.IsActive && a.TelegramUserId != 0)
                    .Select(a => new ValueTuple<Guid?, long>((Guid?)a.Id, a.TelegramUserId))
                    .ToListAsync(ct),

            RecipientScopeType.EventConfirmedParticipants when notification.RecipientId is { } eventId =>
                await db.Registrations.Where(r => r.EventId == eventId && r.Status == RegistrationStatus.Confirmed)
                    .Select(r => new ValueTuple<Guid?, long>((Guid?)r.BotUserId, r.BotUser.TelegramUserId))
                    .Distinct()
                    .ToListAsync(ct),

            RecipientScopeType.EligibleUsers =>
                await db.BotUsers.Where(u => u.BotInstanceId == notification.BotInstanceId &&
                                             !u.IsAdminBlocked && !u.IsTelegramBlocked &&
                                             u.LastStartedAt != null)
                    .Select(u => new ValueTuple<Guid?, long>((Guid?)u.Id, u.TelegramUserId))
                    .ToListAsync(ct),

            _ => []
        };
    }
}

/// <summary>
/// Broadcast engine (spec §21): resumable per-recipient delivery at ~25 msg/s
/// with persistent state so restarts continue where they left off.
/// </summary>
public sealed class BroadcastDeliveryWorker(IServiceScopeFactory scopes, ILogger<BroadcastDeliveryWorker> logger)
    : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
                var sender = scope.ServiceProvider.GetRequiredService<Telegram.TenantTelegramSender>();

                var broadcast = await db.Broadcasts
                    .Include(b => b.Recipients)
                    .Where(b => b.Status == BroadcastStatus.Queued || b.Status == BroadcastStatus.Running)
                    .OrderBy(b => b.CreatedAt)
                    .FirstOrDefaultAsync(ct);

                if (broadcast is null)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                    continue;
                }

                if (broadcast.Status == BroadcastStatus.Queued)
                {
                    broadcast.Status = BroadcastStatus.Running;
                    broadcast.StartedAt = DateTimeOffset.UtcNow;
                    await db.SaveChangesAsync(ct);
                }

                var payload = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(broadcast.SourcePayloadJson);
                var text = payload is not null && payload.TryGetValue("text", out var t) ? t : string.Empty;

                foreach (var recipient in broadcast.Recipients.Where(r => r.Status == BroadcastRecipientStatus.Pending).Take(25))
                {
                    recipient.Attempts++;
                    var sent = await sender.SendTextAsync(broadcast.BotInstanceId, recipient.TelegramUserId, text, ct);

                    recipient.Status = sent ? BroadcastRecipientStatus.Sent : BroadcastRecipientStatus.Failed;
                    recipient.LastError = sent ? null : "Blocked or unreachable";
                    recipient.SentAt = sent ? DateTimeOffset.UtcNow : null;

                    broadcast.SuccessCount = broadcast.Recipients.Count(r => r.Status == BroadcastRecipientStatus.Sent);
                    broadcast.FailedCount = broadcast.Recipients.Count(r => r.Status == BroadcastRecipientStatus.Failed);

                    await db.SaveChangesAsync(ct);
                    await Task.Delay(TimeSpan.FromMilliseconds(40), ct); // rate limit
                }

                if (broadcast.Recipients.All(r => r.Status != BroadcastRecipientStatus.Pending))
                {
                    broadcast.Status = BroadcastStatus.Completed;
                    broadcast.CompletedAt = DateTimeOffset.UtcNow;
                    await db.SaveChangesAsync(ct);
                    logger.LogInformation("Broadcast {Id} completed: {Ok} sent / {Fail} failed",
                        broadcast.Id, broadcast.SuccessCount, broadcast.FailedCount);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Broadcast delivery pass failed");
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }
}




