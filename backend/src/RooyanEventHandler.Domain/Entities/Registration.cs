using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// One user's registration attempt for an event, tracking the full flow state
/// machine (spec §9.1). The operating user is <see cref="BotUserId"/>; the
/// actual attendees are separate <see cref="RegistrationParticipant"/> rows.
/// </summary>
public class Registration : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Target event.</summary>
    public Guid EventId { get; set; }

    /// <summary>The BotUser performing the registration (flow actor / payer).</summary>
    public Guid BotUserId { get; set; }

    /// <summary>Current state-machine position.</summary>
    public RegistrationStatus Status { get; set; } = RegistrationStatus.Started;

    /// <summary>Total people on this registration (main + companions).</summary>
    public int ParticipantCount { get; set; }

    /// <summary>Price x count before discount (Rial).</summary>
    public long OriginalAmount { get; set; }

    /// <summary>Discount applied at calculation time (Rial).</summary>
    public long DiscountAmount { get; set; }

    /// <summary>Amount actually payable (Rial).</summary>
    public long FinalAmount { get; set; }

    /// <summary>Discount used, if any.</summary>
    public Guid? DiscountId { get; set; }

    /// <summary>The invoice created for this registration (null until invoice step).</summary>
    public Guid? InvoiceId { get; set; }

    /// <summary>When the registration was cancelled.</summary>
    public DateTimeOffset? CancelledAt { get; set; }

    // Navigation ------------------------------------------------------------

    /// <summary>Event navigation.</summary>
    public Event Event { get; set; } = null!;

    /// <summary>Operating-user navigation.</summary>
    public BotUser BotUser { get; set; } = null!;

    /// <summary>Ordered attendees.</summary>
    public List<RegistrationParticipant> Participants { get; set; } = [];
}
