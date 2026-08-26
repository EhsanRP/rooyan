using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// An end user interacting with one customer bot via Telegram (spec §5.2).
/// The same human may exist as unrelated rows in different tenants — identity
/// is per-bot by design.
/// </summary>
/// <remarks>
/// Two independent block flags (spec §21):
/// - <see cref="IsTelegramBlocked"/>: Telegram reports the chat is blocked by
///   the user. Reset to false when the user sends /start.
/// - <see cref="IsAdminBlocked"/>: admin decision. NEVER cleared by /start.
/// </remarks>
public class BotUser : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Telegram user id; unique within the tenant.</summary>
    public long TelegramUserId { get; set; }

    /// <summary>Mutable Telegram @username (may be empty / stale).</summary>
    public string? Username { get; set; }

    /// <summary>First name from Telegram profile.</summary>
    public string? FirstName { get; set; }

    /// <summary>Last name from Telegram profile.</summary>
    public string? LastName { get; set; }

    /// <summary>True when Telegram reported a definitive block condition; /start resets it.</summary>
    public bool IsTelegramBlocked { get; set; }

    /// <summary>True while an active BlockedUser row exists for this user; never reset by /start.</summary>
    public bool IsAdminBlocked { get; set; }

    /// <summary>Last time the user pressed Start — used as "eligible audience" signal.</summary>
    public DateTimeOffset? LastStartedAt { get; set; }
}
