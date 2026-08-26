using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// A queued broadcast job (spec §5.7, §11.4–11.5, §20–21). Recipients are
/// snapshotted into <see cref="BroadcastRecipient"/> rows at queue time so
/// delivery is resumable and reportable after restarts.
/// </summary>
public class Broadcast : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Audience type.</summary>
    public BroadcastType Type { get; set; }

    /// <summary>For EventParticipants broadcasts: the target event.</summary>
    public Guid? EventId { get; set; }

    /// <summary>Message payload as composed (text + entities JSON).</summary>
    public string SourcePayloadJson { get; set; } = string.Empty;

    /// <summary>Persisted copy of what the preview showed (audit parity).</summary>
    public string? PreviewPayloadJson { get; set; }

    /// <summary>Aggregate job state.</summary>
    public BroadcastStatus Status { get; set; } = BroadcastStatus.Queued;

    /// <summary>Total recipients snapshotted at creation.</summary>
    public int RecipientCount { get; set; }

    /// <summary>Delivered count, updated by the worker.</summary>
    public int SuccessCount { get; set; }

    /// <summary>Permanently-failed count, updated by the worker.</summary>
    public int FailedCount { get; set; }

    /// <summary>Admin who created the broadcast.</summary>
    public Guid CreatedByAdminId { get; set; }

    /// <summary>When the worker started delivering.</summary>
    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>When all recipients were attempted.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Set when an admin cancelled before completion.</summary>
    public DateTimeOffset? CancelledAt { get; set; }

    // Navigation ------------------------------------------------------------

    /// <summary>Snapshotted recipients with individual delivery state.</summary>
    public List<BroadcastRecipient> Recipients { get; set; } = [];
}
