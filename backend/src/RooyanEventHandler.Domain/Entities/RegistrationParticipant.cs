using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// Join row: one attendee (<see cref="Person"/>) on one registration, with an
/// explicit ordering position (spec §5.4).
/// </summary>
/// <remarks>
/// - Unique per (RegistrationId, PersonId).
/// - Exactly ONE active row per registration has IsMain = true — the flow actor
///   or the person they registered first; used for lists and refund attribution.
/// </remarks>
public class RegistrationParticipant : BaseEntity
{
    /// <summary>Parent registration.</summary>
    public Guid RegistrationId { get; set; }

    /// <summary>Attendee.</summary>
    public Guid PersonId { get; set; }

    /// <summary>Zero-based position in the ordered participant list.</summary>
    public int Position { get; set; }

    /// <summary>Marks the single main participant of the registration.</summary>
    public bool IsMain { get; set; }

    // Navigation ------------------------------------------------------------

    /// <summary>Registration navigation.</summary>
    public Registration Registration { get; set; } = null!;

    /// <summary>Person navigation.</summary>
    public Person Person { get; set; } = null!;
}
