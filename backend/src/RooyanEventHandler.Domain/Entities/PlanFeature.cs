using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// One configurable capability of a plan (spec §17).
/// Boolean capabilities use <see cref="IsEnabled"/> with no limit;
/// numeric limits use <see cref="IsEnabled"/> + <see cref="LimitValue"/>.
/// </summary>
/// <remarks>
/// Feature keys are defined in code (<c>FeatureKeys</c> constants) but every
/// row is database-backed so rollout can be staged without deploys.
/// Unique per (PlanId, FeatureKey).
/// </remarks>
public class PlanFeature : BaseEntity
{
    /// <summary>Owning plan.</summary>
    public Guid PlanId { get; set; }

    /// <summary>Stable key, e.g. <c>MaxActiveEvents</c>, <c>CanBroadcastAllUsers</c>.</summary>
    public string FeatureKey { get; set; } = string.Empty;

    /// <summary>Master switch; disabled features behave as if absent.</summary>
    public bool IsEnabled { get; set; }

    /// <summary>
    /// Numeric cap for countable features (max events, max participants…).
    /// <c>null</c> for boolean features or for "unlimited" numeric features.
    /// </summary>
    public long? LimitValue { get; set; }

    /// <summary>Parent plan navigation.</summary>
    public Plan Plan { get; set; } = null!;
}
