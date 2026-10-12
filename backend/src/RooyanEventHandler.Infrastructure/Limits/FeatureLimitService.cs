using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Infrastructure.Limits;

/// <summary>
/// Plan-limit resolution against the tenant's current subscription (spec §17–18).
/// Limitations are dormant by default: a disabled/missing feature imposes NO
/// restriction. Subscription lifecycle (Active → GracePeriod → Expired) is
/// transitioned by <c>SubscriptionLifecycleWorker</c>; reads stay open in every
/// state, writes are gated via <c>EnsureCanCreateEventAsync</c> /
/// <c>EnsureBotWritableAsync</c>.
/// </summary>
public sealed class FeatureLimitService(IAppDbContext db) : IFeatureLimitService
{
    /// <inheritdoc />
    public async Task<FeatureLimit> GetAsync(Guid botInstanceId, string featureKey, CancellationToken cancellationToken = default)
    {
        var row = await CurrentFeatureRowAsync(botInstanceId, featureKey, cancellationToken);

        return row is null ? new FeatureLimit(false, null) : new FeatureLimit(row.IsEnabled, row.LimitValue);
    }

    /// <inheritdoc />
    public async Task EnsureWithinLimitAsync(
        Guid botInstanceId, string featureKey, long currentUsage, CancellationToken cancellationToken = default)
    {
        var limit = await GetAsync(botInstanceId, featureKey, cancellationToken);

        // Owner decision (limitations dormant by default): a DISABLED numeric
        // limitation imposes NO restriction. Enforcement happens only when the
        // owner activates the limitation AND sets an amount.
        if (!limit.IsEnabled)
        {
            return;
        }

        if (limit.LimitValue is { } max && currentUsage >= max)
        {
            throw new BusinessRuleException("PlanLimitExceeded", $"Plan limit reached for '{featureKey}' (max {max}).");
        }
    }

    /// <inheritdoc />
    public async Task<DateTimeOffset?> GetCurrentPeriodStartAsync(Guid botInstanceId, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        var sub = await db.Subscriptions
            .AsNoTracking()
            .Where(s => s.BotInstanceId == botInstanceId &&
                        s.StartsAt <= now && s.GraceEndsAt > now &&
                        (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod))
            .OrderByDescending(s => s.EndsAt)
            .FirstOrDefaultAsync(cancellationToken);

        return sub?.StartsAt;
    }

    /// <inheritdoc />
    public async Task<SubscriptionAccess> GetSubscriptionAccessAsync(Guid botInstanceId, CancellationToken cancellationToken = default)
    {
        // Dormant compat: tenants that never had a subscription stay unrestricted.
        if (!await db.Subscriptions.AnyAsync(s => s.BotInstanceId == botInstanceId, cancellationToken))
        {
            return SubscriptionAccess.Active;
        }

        var now = DateTimeOffset.UtcNow;

        var sub = await db.Subscriptions
            .AsNoTracking()
            .Where(s => s.BotInstanceId == botInstanceId &&
                        s.StartsAt <= now && s.GraceEndsAt > now &&
                        (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod))
            .OrderByDescending(s => s.EndsAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (sub is null)
        {
            return SubscriptionAccess.ExpiredOrNone;
        }

        return sub.Status == SubscriptionStatus.Active && sub.EndsAt > now
            ? SubscriptionAccess.Active
            : SubscriptionAccess.GracePeriod;
    }

    /// <inheritdoc />
    public async Task EnsureCanCreateEventAsync(Guid botInstanceId, CancellationToken cancellationToken = default)
    {
        await EnsureBotWritableAsync(botInstanceId, cancellationToken);

        if (await GetSubscriptionAccessAsync(botInstanceId, cancellationToken) == SubscriptionAccess.GracePeriod)
        {
            throw new BusinessRuleException("SubscriptionGracePeriod",
                "Subscription grace period: existing data is readable but creating new events is blocked until renewal.");
        }
    }

    /// <inheritdoc />
    public async Task EnsureBotWritableAsync(Guid botInstanceId, CancellationToken cancellationToken = default)
    {
        var bot = await db.BotInstances
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == botInstanceId && b.DeletedAt == null, cancellationToken);

        if (bot is not null && bot.Status == BotInstanceStatus.Deactivated)
        {
            throw new BusinessRuleException("BotDeactivated",
                "This bot is deactivated. Renew the subscription to reactivate it.");
        }

        if (await GetSubscriptionAccessAsync(botInstanceId, cancellationToken) == SubscriptionAccess.ExpiredOrNone &&
            await db.Subscriptions.AnyAsync(s => s.BotInstanceId == botInstanceId, cancellationToken))
        {
            throw new BusinessRuleException("SubscriptionExpired",
                "Subscription expired: the bot is read-only until the subscription is renewed. Data is retained.");
        }
    }

    private async Task<PlanFeature?> CurrentFeatureRowAsync(
        Guid botInstanceId, string featureKey, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;

        return await db.Subscriptions
            .AsNoTracking()
            .Where(s => s.BotInstanceId == botInstanceId &&
                        s.StartsAt <= now && s.GraceEndsAt > now &&
                        (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod))
            .OrderByDescending(s => s.EndsAt)
            .SelectMany(s => s.Plan!.Features.Where(f => f.FeatureKey == featureKey))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
