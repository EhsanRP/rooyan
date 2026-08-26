using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>A discount code (spec §5.6, §8.3). One invoice may apply at most one.</summary>
/// <remarks>
/// - Scope: Public (anyone) or Private (single BotUser via UserId).
/// - Applicability: AllEvents or one SpecificEvent.
/// - Validity is checked at application time; deleting/disabling later never
///   mutates existing invoice snapshots.
/// </remarks>
public class Discount : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>The code users type; unique per bot while active (case-insensitive).</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Public or private scope.</summary>
    public DiscountScopeType ScopeType { get; set; } = DiscountScopeType.Public;

    /// <summary>For Private discounts: the single eligible BotUser.</summary>
    public Guid? UserId { get; set; }

    /// <summary>AllEvents or SpecificEvent.</summary>
    public DiscountApplicabilityType Applicability { get; set; }
        = DiscountApplicabilityType.AllEvents;

    /// <summary>For SpecificEvent applicability: the target event.</summary>
    public Guid? EventId { get; set; }

    /// <summary>How <see cref="Value"/> is interpreted.</summary>
    public DiscountValueType DiscountType { get; set; }

    /// <summary>Whole percentage (1–100) when Percentage, Rial amount when FixedAmount.</summary>
    public long Value { get; set; }

    /// <summary>Optional validity start (UTC).</summary>
    public DateTimeOffset? ValidFrom { get; set; }

    /// <summary>Optional validity end (UTC).</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>Inactive codes cannot be applied to new invoices.</summary>
    public bool IsActive { get; set; } = true;

    // Navigation ------------------------------------------------------------

    /// <summary>Historical redemptions for audit/statistics.</summary>
    public List<DiscountRedemption> Redemptions { get; set; } = [];
}
