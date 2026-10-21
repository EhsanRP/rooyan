using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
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
        services.AddHostedService<SubscriptionLifecycleWorker>();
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
                    if (template == notification.NotificationKey)
                    {
                        // Fail-safe in the renderer returns the raw key — that is
                        // what users would literally receive, so shout about it.
                        logger.LogWarning(
                            "Template file missing for notification key {Key} (expected Resources/Messages/fa/{Key}.json); users will see the raw key",
                            notification.NotificationKey, notification.NotificationKey);
                    }

                    var allDelivered = true;
                    foreach (var (botUserId, telegramUserId, sendViaBotId) in recipients.Take(500))
                    {
                        var senderBotId = sendViaBotId != Guid.Empty
                            ? sendViaBotId
                            : notification.BotInstanceId;
                        var outcome = await sender.SendTextAsync(
                            senderBotId, telegramUserId, template, ct);
                        var delivered = outcome == TelegramSendOutcome.Sent;

                        if (outcome == TelegramSendOutcome.ConfigurationError)
                        {
                            logger.LogError(
                                "Notification {NotificationId} ({Key}) to chat {ChatId} via bot {BotId}: BOT TOKEN INVALID — users must NOT be flagged; rotate the token, restart api+worker",
                                notification.Id, notification.NotificationKey, telegramUserId, senderBotId);
                        }
                        else if (!delivered)
                        {
                            // The sender already logged the Telegram error code;
                            // record WHO failed so the tenant/bot mismatch is visible.
                            logger.LogWarning(
                                "Notification {NotificationId} ({Key}) to chat {ChatId} via bot {BotId} failed (NotReachable)",
                                notification.Id, notification.NotificationKey, telegramUserId, senderBotId);
                        }

                        // Only BotUser rows carry IsTelegramBlocked. AllAdmins recipients
                        // are BotAdmin ids — never touch BotUsers for them (the old code
                        // did FirstAsync on BotUsers with an admin id and could throw or
                        // flag the wrong row). And a broken bot token must NEVER mass-flag
                        // users as blocked — only per-chat NotReachable flags them.
                        if (outcome == TelegramSendOutcome.NotReachable && botUserId is Guid uid &&
                            notification.RecipientScope != RecipientScopeType.AllAdmins)
                        {
                            var user = await db.BotUsers.FirstOrDefaultAsync(u => u.Id == uid, ct);
                            if (user is not null)
                            {
                                user.IsTelegramBlocked = true; // /start resets this (spec §21)
                            }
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

    /// <summary>
    /// Resolves recipients plus the bot whose token must be used for sending.
    /// Admin and client are SEPARATE bots: a user only chats with the client bot,
    /// so user-facing scopes must be sent via the user's own (client) bot —
    /// sending via the admin bot yields Telegram 403. Only AllAdmins is sent
    /// via the notification's (admin) bot.
    /// </summary>
    private static async Task<List<(Guid? BotUserId, long TelegramUserId, Guid SendViaBotId)>> ResolveRecipientsAsync(
        IAppDbContext db, Notification notification, CancellationToken ct)
    {
        return notification.RecipientScope switch
        {
            RecipientScopeType.User when notification.RecipientId is { } userId =>
                await db.BotUsers.Where(u => u.Id == userId && !u.IsAdminBlocked)
                    .Select(u => new ValueTuple<Guid?, long, Guid>((Guid?)u.Id, u.TelegramUserId, u.BotInstanceId))
                    .ToListAsync(ct),

            RecipientScopeType.AllAdmins =>
                await db.BotAdmins.Where(a => a.BotInstanceId == notification.BotInstanceId &&
                                              a.IsActive && a.TelegramUserId != 0)
                    .Select(a => new ValueTuple<Guid?, long, Guid>((Guid?)a.Id, a.TelegramUserId, notification.BotInstanceId))
                    .ToListAsync(ct),

            RecipientScopeType.EventConfirmedParticipants when notification.RecipientId is { } eventId =>
                await db.Registrations.Where(r => r.EventId == eventId && r.Status == RegistrationStatus.Confirmed)
                    .Select(r => new ValueTuple<Guid?, long, Guid>((Guid?)r.BotUserId, r.BotUser.TelegramUserId, r.BotInstanceId))
                    .Distinct()
                    .ToListAsync(ct),

            RecipientScopeType.EligibleUsers =>
                await ResolveEligibleUsersAsync(db, notification, ct),

            // G5: cap reached — every ACTIVE platform owner, one message each,
            // sent with the TENANT's admin-bot token (not the owner bot).
            RecipientScopeType.PlatformOwners =>
                await db.PlatformOwners
                    .Where(o => o.IsActive)
                    .Select(o => new ValueTuple<Guid?, long, Guid>((Guid?)null, o.TelegramUserId, notification.BotInstanceId))
                    .ToListAsync(ct),

            _ => []
        };
    }

    /// <summary>
    /// EligibleUsers notifications are queued with the ADMIN bot id (event owner),
    /// but the users live under its CLIENT bots — so resolve across linked client
    /// bots. Falls back to a direct match when the notification bot has no clients
    /// (i.e. it is itself a client bot).
    /// </summary>
    private static async Task<List<(Guid? BotUserId, long TelegramUserId, Guid SendViaBotId)>> ResolveEligibleUsersAsync(
        IAppDbContext db, Notification notification, CancellationToken ct)
    {
        var clientBotIds = await db.BotInstances
            .Where(b => b.AdminBotInstanceId == notification.BotInstanceId && b.DeletedAt == null)
            .Select(b => b.Id)
            .ToListAsync(ct);

        if (clientBotIds.Count > 0)
        {
            return await db.BotUsers
                .Where(u => clientBotIds.Contains(u.BotInstanceId) &&
                            !u.IsAdminBlocked && !u.IsTelegramBlocked &&
                            u.LastStartedAt != null)
                .Select(u => new ValueTuple<Guid?, long, Guid>((Guid?)u.Id, u.TelegramUserId, u.BotInstanceId))
                .ToListAsync(ct);
        }

        return await db.BotUsers.Where(u => u.BotInstanceId == notification.BotInstanceId &&
                                            !u.IsAdminBlocked && !u.IsTelegramBlocked &&
                                            u.LastStartedAt != null)
            .Select(u => new ValueTuple<Guid?, long, Guid>((Guid?)u.Id, u.TelegramUserId, u.BotInstanceId))
            .ToListAsync(ct);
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
                var text = ExtractBroadcastText(broadcast.SourcePayloadJson, payload);

                if (string.IsNullOrWhiteSpace(text))
                {
                    // Don't hammer Telegram with empty sends — fail visibly instead.
                    logger.LogError(
                        "Broadcast {BroadcastId} has EMPTY text (payload: {Payload}); marking all pending recipients failed",
                        broadcast.Id, broadcast.SourcePayloadJson);
                    foreach (var recipient in broadcast.Recipients.Where(r => r.Status == BroadcastRecipientStatus.Pending))
                    {
                        recipient.Status = BroadcastRecipientStatus.Failed;
                        recipient.LastError = "Broadcast text is empty";
                    }
                    broadcast.Status = BroadcastStatus.Completed;
                    broadcast.CompletedAt = DateTimeOffset.UtcNow;
                    broadcast.FailedCount = broadcast.Recipients.Count(r => r.Status == BroadcastRecipientStatus.Failed);
                    await db.SaveChangesAsync(ct);
                    continue;
                }

                var pending = broadcast.Recipients.Where(r => r.Status == BroadcastRecipientStatus.Pending).Take(25).ToList();

                // Recipients were snapshotted from CLIENT bots but the broadcast row
                // carries the ADMIN bot id. Each user only chats with their client bot,
                // so resolve the sending bot per recipient (no schema change: look up
                // the user's current tenant; fall back to the broadcast's bot).
                var pendingUserIds = pending.Where(r => r.BotUserId.HasValue).Select(r => r.BotUserId!.Value).ToList();
                var tenantByUserId = pendingUserIds.Count > 0
                    ? await db.BotUsers.Where(u => pendingUserIds.Contains(u.Id))
                        .Select(u => new { u.Id, u.BotInstanceId })
                        .ToDictionaryAsync(u => u.Id, u => u.BotInstanceId, ct)
                    : new Dictionary<Guid, Guid>();

                foreach (var recipient in pending)
                {
                    recipient.Attempts++;
                    var senderBotId = recipient.BotUserId.HasValue &&
                                      tenantByUserId.TryGetValue(recipient.BotUserId.Value, out var tenantId) &&
                                      tenantId != Guid.Empty
                        ? tenantId
                        : broadcast.BotInstanceId;
                    var outcome = await sender.SendTextAsync(senderBotId, recipient.TelegramUserId, text, ct);
                    var sent = outcome == TelegramSendOutcome.Sent;

                    if (outcome == TelegramSendOutcome.ConfigurationError)
                    {
                        logger.LogError(
                            "Broadcast {BroadcastId} recipient {ChatId} via bot {BotId} failed: BOT TOKEN INVALID — rotate the token, restart api+worker",
                            broadcast.Id, recipient.TelegramUserId, senderBotId);
                    }
                    else if (!sent)
                    {
                        // The sender already logged the Telegram error code;
                        // record WHICH bot+chat failed so tenant mismatches and
                        // stale tokens are diagnosable from the worker log alone.
                        logger.LogWarning(
                            "Broadcast {BroadcastId} recipient {ChatId} via bot {BotId} failed: NotReachable (attempt {Attempts})",
                            broadcast.Id, recipient.TelegramUserId, senderBotId, recipient.Attempts);
                    }

                    recipient.Status = sent ? BroadcastRecipientStatus.Sent : BroadcastRecipientStatus.Failed;
                    recipient.LastError = sent ? null : outcome == TelegramSendOutcome.ConfigurationError
                        ? $"Bot {senderBotId} token invalid — rotate via PATCH /api/platform/bots/{senderBotId}/token"
                        : $"Not reachable via bot {senderBotId} (blocked? chat not found? see worker log)";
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

    /// <summary>
    /// Extracts the message text from a broadcast payload. The queue side
    /// serializes <c>new { request.Text }</c> (capital T) while old code read
    /// lowercase "text" — that silent mismatch delivered EMPTY strings to
    /// Telegram (HTTP 400 "message text is empty") for every broadcast.
    /// This accepts both casings plus any single non-empty value.
    /// </summary>
    private static string ExtractBroadcastText(string payloadJson, Dictionary<string, string>? payload)
    {
        if (payload is not null)
        {
            if (payload.TryGetValue("text", out var t) && !string.IsNullOrWhiteSpace(t)) return t;
            if (payload.TryGetValue("Text", out t) && !string.IsNullOrWhiteSpace(t)) return t;
            foreach (var v in payload.Values)
            {
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
        }
        else
        {
            // Not a JSON object at all — maybe the raw text was stored directly.
            try
            {
                var raw = System.Text.Json.JsonSerializer.Deserialize<string>(payloadJson);
                if (!string.IsNullOrWhiteSpace(raw)) return raw;
            }
            catch (System.Text.Json.JsonException) { /* fall through to empty */ }
        }
        return string.Empty;
    }
}

/// <summary>
/// Subscription lifecycle worker (spec §18): transitions subscriptions
/// Active → GracePeriod → Expired and deactivates bots whose grace ran out.
/// Reads stay open in every state (existing data remains accessible);
/// writes are gated by <c>IFeatureLimitService</c>. Sweeps every 5 minutes.
/// Renewal (<c>CreateSubscriptionHandler</c>) reactivates the bot.
/// </summary>
public sealed class SubscriptionLifecycleWorker(
    IServiceScopeFactory scopes,
    ILogger<SubscriptionLifecycleWorker> logger,
    PlanEnforcementOptions enforcement)
    : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Master switch OFF = the whole lifecycle system stays frozen.
                if (!enforcement.EnforcementEnabled)
                {
                    await Task.Delay(TimeSpan.FromMinutes(5), ct);
                    continue;
                }

                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
                var now = DateTimeOffset.UtcNow;
                var changed = 0;
                var expiredBotIds = new HashSet<Guid>();

                // Active rows whose end date passed: enter grace when it remains,
                // otherwise expire straight away.
                var actives = await db.Subscriptions
                    .Where(s => s.Status == SubscriptionStatus.Active && s.EndsAt <= now)
                    .Take(200)
                    .ToListAsync(ct);

                foreach (var sub in actives)
                {
                    if (sub.GraceEndsAt > now)
                    {
                        sub.Status = SubscriptionStatus.GracePeriod;
                        AuditWriter.Add(db, now, sub.BotInstanceId, ActorType.System, "worker",
                            "Subscription.GracePeriod", "Subscription", sub.Id, success: true);
                    }
                    else
                    {
                        expiredBotIds.Add(sub.BotInstanceId);
                        Expire(sub, db, now);
                    }
                    changed++;
                }

                // Grace rows whose grace ran out: expire + deactivate the bot.
                var graces = await db.Subscriptions
                    .Where(s => s.Status == SubscriptionStatus.GracePeriod && s.GraceEndsAt <= now)
                    .Take(200)
                    .ToListAsync(ct);

                foreach (var sub in graces)
                {
                    expiredBotIds.Add(sub.BotInstanceId);
                    Expire(sub, db, now);
                    changed++;
                }

                // Expired bots are deactivated (writes blocked, reads stay open).
                // Renewal reactivates them (CreateSubscriptionHandler).
                if (expiredBotIds.Count > 0)
                {
                    var bots = await db.BotInstances
                        .Where(b => expiredBotIds.Contains(b.Id) &&
                                    b.Status != BotInstanceStatus.Deactivated &&
                                    b.DeletedAt == null)
                        .ToListAsync(ct);
                    foreach (var bot in bots)
                    {
                        bot.Status = BotInstanceStatus.Deactivated;
                        AuditWriter.Add(db, now, bot.Id, ActorType.System, "worker",
                            "Bot.Deactivated", "BotInstance", bot.Id, success: true);
                    }
                }

                if (changed > 0)
                {
                    await db.SaveChangesAsync(ct);
                    logger.LogInformation("Subscription lifecycle sweep: {Count} transitions", changed);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Subscription lifecycle sweep failed");
            }

            await Task.Delay(TimeSpan.FromMinutes(5), ct);
        }
    }

    private static void Expire(Subscription sub, IAppDbContext db, DateTimeOffset now)
    {
        sub.Status = SubscriptionStatus.Expired;
        AuditWriter.Add(db, now, sub.BotInstanceId, ActorType.System, "worker",
            "Subscription.Expired", "Subscription", sub.Id, success: true);
    }
}




