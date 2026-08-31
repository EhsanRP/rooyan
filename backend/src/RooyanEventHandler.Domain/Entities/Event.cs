using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// An event run by one customer bot (spec §5.3). Capacity semantics live in
/// <see cref="Rules.CapacityRules"/>; this entity only holds state.
/// </summary>
/// <remarks>
/// Capacity model (spec §8.1):
/// - Capacity counts PEOPLE, not registrations.
/// - <c>Capacity == null &amp;&amp; IsUnlimitedCapacity</c> means unlimited.
/// - Invoice creation reserves capacity; expiry/cancellation releases it;
///   payment approval converts reservations into confirmed participants.
/// - <see cref="OverCapacityClosed"/> is an implementation state flag: after a
///   successful over-capacity acceptance (policy AllowOneTimeOverCapacity) the
///   event is closed until capacity increases or occupancy drops below capacity.
/// </remarks>
public class Event : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Event name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Description as plain text.</summary>
    public string DescriptionText { get; set; } = string.Empty;

    /// <summary>MessageEntity JSON preserving Telegram description formatting.</summary>
    public string? DescriptionEntitiesJson { get; set; }

    /// <summary>
    /// Maximum PEOPLE allowed. Null with <see cref="IsUnlimitedCapacity"/>=true
    /// means unlimited. Admins cannot reduce below confirmed participants.
    /// </summary>
    public int? Capacity { get; set; }

    /// <summary>Mirror flag making "unlimited" explicit and queryable.</summary>
    public bool IsUnlimitedCapacity { get; set; }

    /// <summary>Ticket price per participant in Rial. Currency is fixed by product decision — Rial only.</summary>
    public long PriceRial { get; set; }

    /// <summary>Date exactly as captured from the admin (display string, may be Jalali).</summary>
    public string DateText { get; set; } = string.Empty;

    /// <summary>Time exactly as captured from the admin (display string).</summary>
    public string TimeText { get; set; } = string.Empty;

    /// <summary>
    /// Machine-readable UTC start time when parseable. Nullable because the UI
    /// keeps free-form text; reminders are skipped while null.
    /// </summary>
    public DateTimeOffset? StartsAtUtc { get; set; }

    /// <summary>Free-text location label.</summary>
    public string LocationText { get; set; } = string.Empty;

    /// <summary>Optional Telegram location latitude.</summary>
    public double? LocationLatitude { get; set; }

    /// <summary>Optional Telegram location longitude.</summary>
    public double? LocationLongitude { get; set; }

    /// <summary>Telegram file id for admin bot (when admin uploaded the photo).</summary>
    public string? PosterAdminFileId { get; set; }

    /// <summary>Telegram file id for client bot (when client bot uploaded/received the photo).</summary>
    public string? PosterClientFileId { get; set; }

    /// <summary>Bumped whenever guides change so bots can refresh cached views.</summary>
    public int GuideVersion { get; set; }

    /// <summary>Lifecycle state.</summary>
    public EventStatus Status { get; set; } = EventStatus.Active;

    /// <summary>Over-capacity behaviour configured per event.</summary>
    public RegistrationOverCapacityPolicy RegistrationOverCapacityPolicy { get; set; }
        = RegistrationOverCapacityPolicy.RejectOverCapacity;

    /// <summary>
    /// True after a successful over-capacity reservation; blocks further
    /// registrations until capacity increases or occupancy falls below capacity.
    /// </summary>
    public bool OverCapacityClosed { get; set; }

    /// <summary>Unique-per-tenant token embedded in the shareable deep link (/start event_&lt;token&gt;).</summary>
    public string DeepLinkToken { get; set; } = string.Empty;

    // Navigation ------------------------------------------------------------

    /// <summary>Guide sections attached to this event.</summary>
    public List<EventGuide> Guides { get; set; } = [];

    /// <summary>Registrations opened for this event.</summary>
    public List<Registration> Registrations { get; set; } = [];

    /// <summary>Reservations currently or previously holding capacity.</summary>
    public List<Reservation> Reservations { get; set; } = [];
}
