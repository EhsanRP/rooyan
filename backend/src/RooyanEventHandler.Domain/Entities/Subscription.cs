using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// A subscription binds a bot to a plan for a period (spec §18).
/// History is retained: renewals create NEW rows; only one row per bot is
/// "current" at any time.
/// </summary>
/// <remarks>
/// Lifecycle: Active → (EndsAt reached) → GracePeriod → (GraceEndsAt reached)
/// → Expired. Renewal creates a fresh Active row and reactivates the bot.
/// Trial plans use the same table; a trial is simply a subscription whose plan
/// has Type=Trial and EndsAt = StartsAt + BillingPeriodDays.
/// </remarks>
public class Subscription : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>The subscribed plan (Free/Trial/Paid).</summary>
    public Guid PlanId { get; set; }

    /// <summary>Current lifecycle state.</summary>
    public SubscriptionStatus Status { get; set; } = SubscriptionStatus.Active;

    /// <summary>UTC start of the covered period.</summary>
    public DateTimeOffset StartsAt { get; set; }

    /// <summary>UTC end of the covered period (grace begins here when it ends).</summary>
    public DateTimeOffset EndsAt { get; set; }

    /// <summary>UTC moment grace period finishes and the bot expires.</summary>
    public DateTimeOffset GraceEndsAt { get; set; }

    // Navigation ------------------------------------------------------------

    /// <summary>Subscribed plan navigation.</summary>
    public Plan Plan { get; set; } = null!;
}
