using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// History record of an admin blocking a BotUser (spec §5.2).
/// A row is created on block; on unblock the SAME row is updated
/// (<c>UnblockedAt</c>/<c>UnblockedByAdminId</c>) and deactivated so history stays intact.
/// </summary>
/// <remarks>Admin block is fully independent of <c>BotUser.IsTelegramBlocked</c>.</remarks>
public class BlockedUser : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>The blocked end-user.</summary>
    public Guid BotUserId { get; set; }

    /// <summary>Admin-provided reason for blocking.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>When the block was applied.</summary>
    public DateTimeOffset BlockedAt { get; set; }

    /// <summary>Admin who blocked.</summary>
    public Guid BlockedByAdminId { get; set; }

    /// <summary>When unblocked; null while still blocked.</summary>
    public DateTimeOffset? UnblockedAt { get; set; }

    /// <summary>Admin who unblocked; null while still blocked.</summary>
    public Guid? UnblockedByAdminId { get; set; }

    /// <summary>False only after an unblock; true marks a currently-active block.</summary>
    public bool IsActive { get; set; } = true;
}
