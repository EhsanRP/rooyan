using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// A sellable plan of the platform. Owner decision: Trial and Free are
/// ordinary, fully platform-managed plans (Type differentiates them), so the
/// spec's separate BotTrial/TrialPolicy tables were intentionally dropped.
/// </summary>
public class Plan : BaseEntity
{
    /// <summary>Human-friendly name shown in owner-bot menus.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Stable unique code used by API clients, e.g. <c>FREE</c>, <c>TRIAL</c>, <c>PRO</c>.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Price in Rial per billing period (0 for Free/Trial).</summary>
    public long PriceRial { get; set; }

    /// <summary>
    /// Billing period length in days. For Trial plans this IS the trial
    /// duration (e.g. 14). For Free plans it is informational.
    /// </summary>
    public int BillingPeriodDays { get; set; }

    /// <summary>Distinguishes Free / Trial / Paid plans.</summary>
    public PlanType Type { get; set; } = PlanType.Paid;

    /// <summary>Only active plans can be selected for new subscriptions.</summary>
    public bool IsActive { get; set; } = true;

    // Navigation ------------------------------------------------------------

    /// <summary>Feature switches/limits attached to this plan.</summary>
    public List<PlanFeature> Features { get; set; } = [];

    /// <summary>Subscription history referencing this plan.</summary>
    public List<Subscription> Subscriptions { get; set; } = [];
}
