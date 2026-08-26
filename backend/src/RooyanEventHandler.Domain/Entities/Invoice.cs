using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// The payable bill for a registration. All amounts and discount details are
/// SNAPSHOTS — later changes to event price or discount never mutate them (spec §8.2).
/// </summary>
/// <remarks>
/// - Creating the invoice also creates its capacity-holding <see cref="Reservation"/>.
/// - Expiry releases the reservation. Exactly one warning is sent per invoice.
/// - 1:1 with Payment (unique InvoiceId on Payment) which makes financial
///   operations idempotent by state-machine guards.
/// </remarks>
public class Invoice : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Registration this bill belongs to.</summary>
    public Guid RegistrationId { get; set; }

    /// <summary>Lifecycle state.</summary>
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Active;

    /// <summary>Amount before discount (Rial snapshot).</summary>
    public long OriginalAmount { get; set; }

    /// <summary>Discount applied (Rial snapshot).</summary>
    public long DiscountAmount { get; set; }

    /// <summary>Payable amount (Rial snapshot).</summary>
    public long FinalAmount { get; set; }

    /// <summary>Discount code as applied (null when none).</summary>
    public string? DiscountCodeSnapshot { get; set; }

    /// <summary>Discount type snapshot (Percentage/FixedAmount); null when none.</summary>
    public DiscountValueType? DiscountTypeSnapshot { get; set; }

    /// <summary>Discount value snapshot (percent or Rial); null when none.</summary>
    public long? DiscountValueSnapshot { get; set; }

    /// <summary>UTC expiry; reservation dies with it.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Set once when the warning threshold notification fired (spec §8.2: exactly once).</summary>
    public DateTimeOffset? WarningSentAt { get; set; }

    /// <summary>Set by the expiry worker when transitioning to Expired.</summary>
    public DateTimeOffset? ExpiredAt { get; set; }

    /// <summary>Set on user/admin cancellation.</summary>
    public DateTimeOffset? CancelledAt { get; set; }

    // Navigation ------------------------------------------------------------

    /// <summary>Registration navigation.</summary>
    public Registration Registration { get; set; } = null!;

    /// <summary>The payment attached to this invoice (created on receipt submission).</summary>
    public Payment Payment { get; set; } = null!;
}
