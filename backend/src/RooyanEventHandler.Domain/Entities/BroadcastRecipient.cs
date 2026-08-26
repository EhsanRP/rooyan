using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// One recipient of a broadcast with its own resumable delivery state (spec §21).
/// The worker processes Pending rows only; state survives restarts.
/// </summary>
public class BroadcastRecipient : BaseEntity
{
    /// <summary>Parent broadcast.</summary>
    public Guid BroadcastId { get; set; }

    /// <summary>Tenant user when known (may be null for historical contacts).</summary>
    public Guid? BotUserId { get; set; }

    /// <summary>Telegram chat id to deliver to.</summary>
    public long TelegramUserId { get; set; }

    /// <summary>Delivery state.</summary>
    public BroadcastRecipientStatus Status { get; set; } = BroadcastRecipientStatus.Pending;

    /// <summary>How many send attempts were made (bounded retry policy).</summary>
    public int Attempts { get; set; }

    /// <summary>Last error message when failed permanently.</summary>
    public string? LastError { get; set; }

    /// <summary>Delivery timestamp when sent.</summary>
    public DateTimeOffset? SentAt { get; set; }
}
