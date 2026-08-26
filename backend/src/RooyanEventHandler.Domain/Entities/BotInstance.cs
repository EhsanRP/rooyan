using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// The tenant root: one customer's independent Telegram event bot (spec §4).
/// All customer data carries this id and never crosses instances.
/// </summary>
public class BotInstance : BaseEntity
{
    /// <summary>Owning customer (platform-scoped identity).</summary>
    public Guid CustomerId { get; set; }

    /// <summary>Internal display name chosen at provisioning.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The bot's Telegram @username; unique among non-deleted instances.</summary>
    public string BotUsername { get; set; } = string.Empty;

    /// <summary>Telegram numeric bot id; unique among non-deleted instances.</summary>
    public string TelegramBotId { get; set; } = string.Empty;

    /// <summary>
    /// Bot token encrypted at rest via ASP.NET DataProtection (spec §23).
    /// Only the backend decrypts it — to send notifications or verify webhook
    /// identity. Never returned by any API response.
    /// </summary>
    public string BotTokenEncrypted { get; set; } = string.Empty;

    /// <summary>Activation state controlled by the platform owner.</summary>
    public BotInstanceStatus Status { get; set; } = BotInstanceStatus.Active;

    // Navigation ------------------------------------------------------------

    /// <summary>Owning customer navigation.</summary>
    public Customer Customer { get; set; } = null!;

    /// <summary>API credentials that may act on behalf of this tenant.</summary>
    public List<BotCredential> Credentials { get; set; } = [];

    /// <summary>Subscription history of this bot.</summary>
    public List<Subscription> Subscriptions { get; set; } = [];
}
