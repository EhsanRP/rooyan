namespace RooyanEventHandler.Application.Abstractions;

/// <summary>
/// Result of resolving one feature key for a tenant through its current plan.
/// </summary>
/// <param name="IsEnabled">Master switch of the feature.</param>
/// <param name="LimitValue">Numeric cap when countable; null = unlimited/disabled per IsEnabled.</param>
public readonly record struct FeatureLimit(bool IsEnabled, long? LimitValue);

/// <summary>
/// Write-access level derived from the tenant's subscription lifecycle (spec §18).
/// </summary>
public enum SubscriptionAccess
{
    /// <summary>Fully usable: inside the paid/trial window, or never subscribed (dormant compat).</summary>
    Active,

    /// <summary>End date passed but grace continues: reads allowed, new-event creation blocked.</summary>
    GracePeriod,

    /// <summary>No usable subscription (expired/disabled): writes blocked, reads stay open.</summary>
    ExpiredOrNone
}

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

    /// <summary>
    /// Start of the tenant's current usable subscription period, or null when
    /// there is none (period-scoped quotas treat null as unrestricted).
    /// </summary>
    Task<DateTimeOffset?> GetCurrentPeriodStartAsync(Guid botInstanceId, CancellationToken cancellationToken = default);

    /// <summary>Resolves the tenant's subscription write-access level (spec §18).</summary>
    Task<SubscriptionAccess> GetSubscriptionAccessAsync(Guid botInstanceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Event-creation gate: grace throws <c>BusinessRuleException("SubscriptionGracePeriod")</c>,
    /// expired/deactivated throws <c>BusinessRuleException("SubscriptionExpired")</c>
    /// or <c>ForbiddenException("BotDeactivated")</c>.
    /// </summary>
    Task EnsureCanCreateEventAsync(Guid botInstanceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// General write gate: expired/deactivated throws; grace passes through.
    /// </summary>
    Task EnsureBotWritableAsync(Guid botInstanceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Registration-flow gate: blocks ONLY when the owner manually deactivated
    /// the bot. Subscription expiry/grace intentionally passes through so
    /// participants of ongoing events keep registering (owner decision).
    /// </summary>
    Task EnsureRegistrationAllowedAsync(Guid botInstanceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Proactive status probe for bots: returns the code the gates <i>would</i>
    /// throw (<c>BotDeactivated</c> / <c>SubscriptionExpired</c> /
    /// <c>SubscriptionGracePeriod</c> when <paramref name="forCreate"/>),
    /// or null when the operation is allowed. Always null while enforcement
    /// is disabled.
    /// </summary>
    Task<string?> GetWriteBlockCodeAsync(Guid botInstanceId, bool forCreate, CancellationToken cancellationToken = default);
}
