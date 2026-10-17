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

    // ─── Owner-managed quota adjustments (owner-bot "increase/decrease") ─────
    // Stored as SIGNED adjustments on TOP of the plan's own limits; EndsAt and
    // GraceEndsAt are physically shifted when ExtraDays changes, so every gate
    // that reads the window sees the day-extension automatically.

    /// <summary>Extra days added by the platform owner to THIS subscription row
    /// (shifts EndsAt/GraceEndsAt; reset to zero on renewal with a new plan).</summary>
    public int ExtraDays { get; set; }

    /// <summary>Extra events quota added on top of MaxEventsPerPeriod.</summary>
    public int ExtraEvents { get; set; }

    /// <summary>Extra confirmed-registration slots added on top of MaxTotalParticipants.</summary>
    public int ExtraParticipants { get; set; }

    // Navigation ------------------------------------------------------------

    /// <summary>Subscribed plan navigation.</summary>
    public Plan Plan { get; set; } = null!;
}
