using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// Historical record of one discount application on one invoice (spec §5.6).
/// Used for audit and statistics (per-private / per-public usage).
/// Does NOT itself enforce single-use limits — global limits are a future policy.
/// </summary>
public class DiscountRedemption : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Discount that was used.</summary>
    public Guid DiscountId { get; set; }

    /// <summary>Invoice where it was applied.</summary>
    public Guid InvoiceId { get; set; }

    /// <summary>User who applied the code.</summary>
    public Guid BotUserId { get; set; }

    /// <summary>Amount saved in Rial (snapshot at application time).</summary>
    public long Amount { get; set; }

    /// <summary>When the redemption happened.</summary>
    public DateTimeOffset RedeemedAt { get; set; }
}
