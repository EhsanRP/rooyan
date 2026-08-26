using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// Capacity-holding reservation created together with its invoice (spec §5.4, §8.1).
/// Exactly one ACTIVE reservation per invoice.
/// </summary>
public class Reservation : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Event whose capacity is held.</summary>
    public Guid EventId { get; set; }

    /// <summary>Owning invoice.</summary>
    public Guid InvoiceId { get; set; }

    /// <summary>How many people are held.</summary>
    public int ParticipantCount { get; set; }

    /// <summary>Lifecycle state.</summary>
    public ReservationStatus Status { get; set; } = ReservationStatus.Active;

    /// <summary>Dies together with the invoice expiry.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Filled when released (cancel/reject).</summary>
    public DateTimeOffset? ReleasedAt { get; set; }

    /// <summary>Filled when payment approval confirms it.</summary>
    public DateTimeOffset? ConfirmedAt { get; set; }
}
