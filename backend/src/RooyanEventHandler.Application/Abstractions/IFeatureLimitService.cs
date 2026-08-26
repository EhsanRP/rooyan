namespace RooyanEventHandler.Application.Abstractions;

/// <summary>
/// Result of resolving one feature key for a tenant through its current plan.
/// </summary>
/// <param name="IsEnabled">Master switch of the feature.</param>
/// <param name="LimitValue">Numeric cap when countable; null = unlimited/disabled per IsEnabled.</param>
public readonly record struct FeatureLimit(bool IsEnabled, long? LimitValue);

/// <summary>
/// Central plan-limit checker (spec §17): feature checks live here, NOT scattered
/// across controllers/handlers.
/// </summary>
public interface IFeatureLimitService
{
    /// <summary>
    /// Resolves a feature key against the bot's current subscription plan.
    /// Missing subscription or missing feature row → disabled.
    /// </summary>
    /// <param name="botInstanceId">Tenant.</param>
    /// <param name="featureKey">Stable key, e.g. <c>MaxActiveEvents</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Resolved limit info.</returns>
    Task<FeatureLimit> GetAsync(Guid botInstanceId, string featureKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ensures a numeric limit is not exceeded: throws <c>BusinessRuleException("PlanLimitExceeded")</c>
    /// when disabled or when <paramref name="currentUsage"/> ≥ limit.
    /// </summary>
    /// <param name="botInstanceId">Tenant.</param>
    /// <param name="featureKey">Feature key.</param>
    /// <param name="currentUsage">Current usage count.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task EnsureWithinLimitAsync(Guid botInstanceId, string featureKey, long currentUsage, CancellationToken cancellationToken = default);
}
