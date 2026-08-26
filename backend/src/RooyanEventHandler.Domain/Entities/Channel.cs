using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>A user-facing Telegram channel link promoted inside the customer bot (spec §5.2).</summary>
public class Channel : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Channel title displayed to users.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Full https://t.me/... URL of the channel.</summary>
    public string TelegramUrl { get; set; } = string.Empty;

    /// <summary>Display ordering.</summary>
    public int SortOrder { get; set; }

    /// <summary>Only active channels are listed.</summary>
    public bool IsActive { get; set; } = true;
}
