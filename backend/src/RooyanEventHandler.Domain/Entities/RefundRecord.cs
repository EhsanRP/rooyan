using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// A recorded refund against an approved payment (spec §5.5).
/// Money movement is external/manual — this is bookkeeping only.
/// </summary>
/// <remarks>
/// Revenue = approved payments − recorded refunds. Removing a participant with
/// "money refunded" creates one of these and reduces event revenue.
/// </remarks>
public class RefundRecord : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>The approved payment being (partially/fully) refunded.</summary>
    public Guid PaymentId { get; set; }

    /// <summary>Specific participant refunded, when the refund is per-person; null for whole registrations.</summary>
    public Guid? RegistrationParticipantId { get; set; }

    /// <summary>Refunded amount in Rial.</summary>
    public long Amount { get; set; }

    /// <summary>True once admin confirms the external transfer happened.</summary>
    public bool IsRefunded { get; set; }

    /// <summary>When the refund was recorded.</summary>
    public DateTimeOffset RecordedAt { get; set; }

    /// <summary>Admin recording the refund.</summary>
    public Guid RecordedByAdminId { get; set; }

    /// <summary>Free-text note (reason, transfer reference…).</summary>
    public string? Note { get; set; }
}
