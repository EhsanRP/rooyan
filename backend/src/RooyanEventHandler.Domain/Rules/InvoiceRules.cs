using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Rules;

/// <summary>
/// Invoice amount arithmetic (spec §8.2). Amounts are Rial integers.
/// All invoice values are immutable snapshots once created — this calculator
/// is invoked exactly once, at invoice creation.
/// </summary>
public static class InvoiceRules
{
    /// <summary>
    /// Computes the original amount for an event registration.
    /// </summary>
    /// <param name="pricePerParticipantRial">Event price per person.</param>
    /// <param name="participantCount">Total participants (main + companions).</param>
    /// <returns>Original amount in Rial.</returns>
    public static long ComputeOriginalAmount(long pricePerParticipantRial, int participantCount)
        => Math.Max(0, pricePerParticipantRial) * Math.Max(0, participantCount);

    /// <summary>
    /// Applies a discount amount to an original amount and derives the final payable value.
    /// </summary>
    /// <param name="originalAmountRial">Original amount.</param>
    /// <param name="discountAmountRial">Discount to subtract (already validated/capped).</param>
    /// <returns>Tuple of stored discount and final amounts.</returns>
    public static (long DiscountAmount, long FinalAmount) ApplyDiscount(
        long originalAmountRial,
        long discountAmountRial)
    {
        var capped = Math.Clamp(discountAmountRial, 0, originalAmountRial);
        return (capped, originalAmountRial - capped);
    }

    /// <summary>
    /// Whether the expiration-warning notification should fire for this invoice now
    /// (spec §8.2: exactly ONE warning per invoice, at the configured threshold).
    /// </summary>
    /// <param name="status">Current invoice status.</param>
    /// <param name="warningSentAt">When the warning already fired (null = not yet).</param>
    /// <param name="expiresAt">Invoice expiry.</param>
    /// <param name="warningThresholdMinutes">Configured warning lead time in minutes.</param>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <returns>True when the warning must be sent right now.</returns>
    public static bool ShouldSendExpiryWarning(
        InvoiceStatus status,
        DateTimeOffset? warningSentAt,
        DateTimeOffset expiresAt,
        int warningThresholdMinutes,
        DateTimeOffset nowUtc)
        => status is InvoiceStatus.Active or InvoiceStatus.WarningSent
           && warningSentAt is null
           && nowUtc >= expiresAt.AddMinutes(-warningThresholdMinutes)
           && nowUtc < expiresAt;
}
