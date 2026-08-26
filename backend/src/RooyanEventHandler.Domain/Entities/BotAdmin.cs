using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// An administrator of one customer bot. The customer owner is the
/// SuperAdmin: exactly one active row with Role=SuperAdmin per bot, and it
/// can never be deleted or deactivated (spec §3, §5.2).
/// </summary>
public class BotAdmin : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>
    /// Linked BotUser when the admin interacts through Telegram.
    /// Nullable so a SuperAdmin can exist before ever pressing /start.
    /// </summary>
    public Guid? BotUserId { get; set; }

    /// <summary>Telegram user id used for callback authorization; unique while active.</summary>
    public long TelegramUserId { get; set; }

    /// <summary>Display @username; editable per authorized rules.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary><see cref="BotAdminRole.Admin"/> or the protected <see cref="BotAdminRole.SuperAdmin"/>.</summary>
    public BotAdminRole Role { get; set; } = BotAdminRole.Admin;

    /// <summary>Only active admins hold permissions. SuperAdmin rows must stay active.</summary>
    public bool IsActive { get; set; } = true;
}
