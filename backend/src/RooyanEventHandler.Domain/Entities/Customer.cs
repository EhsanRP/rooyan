using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// Platform-scoped customer identity — the event owner who purchases bots (spec §4).
/// One customer may own multiple independent BotInstances.
/// </summary>
public class Customer : BaseEntity
{
    /// <summary>Telegram user id; unique among non-deleted customers.</summary>
    public long TelegramUserId { get; set; }

    /// <summary>Telegram @username at registration time (mutable profile data).</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Display name used in platform listings.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Soft on/off switch for the customer account.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Bot instances owned by this customer (tenant roots).</summary>
    public List<BotInstance> BotInstances { get; set; } = [];
}
