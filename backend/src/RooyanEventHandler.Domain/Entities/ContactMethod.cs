using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// One support/contact entry shown in the bot's contact section (spec §5.2).
/// Separate records for Telegram, Instagram, phone, WhatsApp… Empty values are never displayed.
/// </summary>
public class ContactMethod : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Channel kind controlling rendering/icon.</summary>
    public ContactMethodType Type { get; set; }

    /// <summary>The actual handle/link/number.</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>Optional label shown instead of the raw type name.</summary>
    public string? DisplayLabel { get; set; }

    /// <summary>Display ordering among contact entries.</summary>
    public int SortOrder { get; set; }

    /// <summary>Only active methods appear in the bot UI.</summary>
    public bool IsActive { get; set; } = true;
}
