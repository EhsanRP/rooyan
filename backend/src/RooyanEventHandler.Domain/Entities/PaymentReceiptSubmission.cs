using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// One receipt submission batch — a Telegram media album counts as ONE
/// submission containing multiple <see cref="PaymentReceiptFile"/> rows (spec §11.2).
/// </summary>
public class PaymentReceiptSubmission : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Payment being evidenced.</summary>
    public Guid PaymentId { get; set; }

    /// <summary>Telegram media_group_id when the batch was an album; null for single photos.</summary>
    public string? TelegramMediaGroupId { get; set; }

    /// <summary>BotUser who submitted.</summary>
    public Guid SubmittedByBotUserId { get; set; }

    /// <summary>Arrival timestamp.</summary>
    public DateTimeOffset SubmittedAt { get; set; }

    /// <summary>Batch state.</summary>
    public ReceiptSubmissionStatus Status { get; set; } = ReceiptSubmissionStatus.Received;

    /// <summary>Reason when the submission itself is rejected (e.g. unreadable image).</summary>
    public string? RejectionReason { get; set; }

    // Navigation ------------------------------------------------------------

    /// <summary>Files in this batch, ordered by <see cref="PaymentReceiptFile.SortOrder"/>.</summary>
    public List<PaymentReceiptFile> Files { get; set; } = [];
}
