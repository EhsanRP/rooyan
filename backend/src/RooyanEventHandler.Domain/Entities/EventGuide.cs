using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>One ordered section of an event guide shown before/after registration (spec §5.3).</summary>
public class EventGuide : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Parent event.</summary>
    public Guid EventId { get; set; }

    /// <summary>Section title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Section body as plain text.</summary>
    public string ContentText { get; set; } = string.Empty;

    /// <summary>MessageEntity JSON preserving Telegram formatting of the body.</summary>
    public string? ContentEntitiesJson { get; set; }

    /// <summary>Ordering among the event's sections.</summary>
    public int SortOrder { get; set; }

    /// <summary>Inactive sections are hidden from users but kept for history.</summary>
    public bool IsActive { get; set; } = true;

    // Navigation ------------------------------------------------------------

    /// <summary>Parent event navigation.</summary>
    public Event Event { get; set; } = null!;
}
