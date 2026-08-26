using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Infrastructure.Limits;

/// <summary>
/// Plan-limit resolution against the tenant's current subscription (spec §17).
/// A disabled/missing/expired subscription means every feature is OFF.
/// </summary>
public sealed class FeatureLimitService(IAppDbContext db) : IFeatureLimitService
{
    /// <inheritdoc />
    public async Task<FeatureLimit> GetAsync(Guid botInstanceId, string featureKey, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        var row = await db.Subscriptions
            .AsNoTracking()
            .Where(s => s.BotInstanceId == botInstanceId &&
                        s.StartsAt <= now && s.EndsAt > now &&
                        (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod))
            .OrderByDescending(s => s.EndsAt)
            .SelectMany(s => s.Plan!.Features.Where(f => f.FeatureKey == featureKey))
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? new FeatureLimit(false, null) : new FeatureLimit(row.IsEnabled, row.LimitValue);
    }

    /// <inheritdoc />
    public async Task EnsureWithinLimitAsync(
        Guid botInstanceId, string featureKey, long currentUsage, CancellationToken cancellationToken = default)
    {
        var limit = await GetAsync(botInstanceId, featureKey, cancellationToken);

        if (!limit.IsEnabled)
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
}

