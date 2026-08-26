using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Rules;

/// <summary>
/// Pure discount arithmetic and validity checks (spec §8.3).
/// Snapshotted invoices are NEVER recalculated — these rules run only at
/// application time.
/// </summary>
public static class DiscountRules
{
    /// <summary>
    /// Validates a discount against the current moment, user, and event.
    /// </summary>
    /// <param name="discount">Candidate discount.</param>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <param name="botUserId">Applying user (for Private scope check).</param>
    /// <param name="eventId">Target event (for SpecificEvent check).</param>
    /// <returns>Null when valid; otherwise a machine-readable rejection reason.</returns>
    public static string? Validate(
        Discount discount,
        DateTimeOffset nowUtc,
        Guid botUserId,
        Guid eventId)
    {
        if (!discount.IsActive)
        {
            return "DiscountInactive";
        }

        if (discount.ValidFrom is { } from && nowUtc < from)
        {
            return "DiscountNotStarted";
        }

        if (discount.ExpiresAt is { } until && nowUtc > until)
        {
            return "DiscountExpired";
        }

        if (discount.ScopeType == DiscountScopeType.Private && discount.UserId != botUserId)
        {
            return "DiscountPrivateScope";
        }

        if (discount.Applicability == DiscountApplicabilityType.SpecificEvent &&
            discount.EventId != eventId)
        {
            return "DiscountWrongEvent";
        }

        return null;
    }

    /// <summary>
    /// Computes the discount amount for a base price.
    /// Percentage values must be 1–100; fixed amounts cannot exceed the base.
    /// </summary>
    /// <param name="discount">The discount being applied.</param>
    /// <param name="baseAmountRial">Original amount in Rial.</param>
    /// <returns>Discount amount in Rial, never negative, capped at the base amount.</returns>
    public static long ComputeAmount(Discount discount, long baseAmountRial)
    {
        var amount = discount.DiscountType switch
        {
            DiscountValueType.Percentage => baseAmountRial * discount.Value / 100,
            DiscountValueType.FixedAmount => discount.Value,
            _ => 0
        };

        return Math.Clamp(amount, 0, baseAmountRial);
    }
}
