using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Infrastructure.Notifications;

/// <summary>
/// Queues the two cap-reached notification rows (G3 admins via AllAdmins scope,
/// G5 active platform owners via the new PlatformOwners scope). Templates:
/// <c>Resources/Messages/fa/PlanLimitReached.json</c> and
/// <c>Resources/Messages/fa/OwnerCapReached.json</c>.
/// Fires ONLY when usage-after == effective cap (exact boundary, no spam);
/// every failure stays inside a try/catch so delivery must never break the
/// main action that just succeeded.
/// </summary>
public sealed class CapReachedNotifier(IAppDbContext db, IFeatureLimitService features, IDateTime now)
    : ICapReachedNotifier
{
    /// <inheritdoc />
    public async Task NotifyIfReachedAsync(
        Guid botInstanceId, string featureKey, long usageAfter, CancellationToken cancellationToken = default)
    {
        try
        {
            // Master-switch independent on purpose: GetAsync reads only the plan
            // row (owner decision 2 — informing admins is separate from enforcement).
            var limit = await features.GetAsync(botInstanceId, featureKey, cancellationToken);
            if (!limit.IsEnabled || limit.LimitValue is not { } cap || usageAfter != cap)
            {
                return;
            }

            var bot = await db.BotInstances.AsNoTracking()
                .FirstOrDefaultAsync(b => b.Id == botInstanceId, cancellationToken);
            var tenantName = !string.IsNullOrWhiteSpace(bot?.Name)
                ? bot!.Name
                : !string.IsNullOrWhiteSpace(bot?.BotUsername) ? bot!.BotUsername : botInstanceId.ToString();

            var notification = new Notification
            {
                BotInstanceId = botInstanceId,
                NotificationKey = "PlanLimitReached",
                RecipientScope = RecipientScopeType.AllAdmins,
                RecipientId = null,
                PayloadJson = JsonSerializer.Serialize(new { CapTitle = CapTitleOf(featureKey) }),
                ScheduledAt = now.UtcNow
            };
            db.Notifications.Add(notification);

            // G5: one owner copy per active platform owner — the delivery worker
            // expands this scope to active owners and sends with the TENANT's
            // admin-bot token (single row; scope resolution fans out recipients).
            db.Notifications.Add(new Notification
            {
                BotInstanceId = botInstanceId,
                NotificationKey = "OwnerCapReached",
                RecipientScope = RecipientScopeType.PlatformOwners,
                RecipientId = null,
                PayloadJson = JsonSerializer.Serialize(new { TenantName = tenantName, CapTitle = CapTitleOf(featureKey) }),
                ScheduledAt = now.UtcNow
            });

            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception)
        {
            // Notification must never break the action that just succeeded.
            //arker: delivery failures surface in the worker logs instead.
        }
    }

    /// <summary>Persian human title for the cap family of a feature key.</summary>
    private static string CapTitleOf(string featureKey) => featureKey switch
    {
        FeatureKeys.MaxTotalEvents => "رویداد",
        FeatureKeys.MaxActiveEvents => "رویداد",
        FeatureKeys.MaxEventsPerPeriod => "رویداد",
        FeatureKeys.MaxTotalParticipants => "ثبت‌نامی",
        FeatureKeys.MaxParticipantsPerEvent => "ثبت‌نامی",
        _ => featureKey
    };
}
