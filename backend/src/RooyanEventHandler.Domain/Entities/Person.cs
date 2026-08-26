using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.ValueObjects;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// A real-world attendee recorded inside one tenant. Participants of a
/// registration reference Person rows (spec §5.2).
/// </summary>
/// <remarks>
/// De-duplication (owner decision): when a new registration's phone matches an
/// ACTIVE Person in the same bot, the existing row is REUSED and name fields
/// are refreshed — never duplicated. Attendee history therefore stays unified
/// and MaxTotalParticipants counts distinct persons.
/// Uniqueness: normalized phone is unique per bot among active rows.
/// </remarks>
public class Person : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Attendee first name.</summary>
    public string FirstName { get; set; } = string.Empty;

    /// <summary>Attendee last name.</summary>
    public string LastName { get; set; } = string.Empty;

    /// <summary>Phone exactly as entered (display).</summary>
    public string PhoneNumber { get; set; } = string.Empty;

    /// <summary>Normalized digits used for uniqueness/matching (<see cref="PhoneNumber.Normalize"/>).</summary>
    public string PhoneNumberNormalized { get; set; } = string.Empty;

    /// <summary>
    /// Optional supplementary Telegram identity captured opportunistically;
    /// NOT required and not unique.
    /// </summary>
    public long? TelegramUserId { get; set; }
}
