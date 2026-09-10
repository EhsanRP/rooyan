using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// A single receipt file inside a submission batch.
/// </summary>
/// <remarks>
/// Stores BOTH Telegram file ids (client bot's and admin bot's) plus a DB copy
/// of the bytes used for bot-to-bot forwarding (spec §5.5).
/// Never logged (spec §23).
/// </remarks>
public class PaymentReceiptFile : BaseEntity
{
    /// <summary>Parent submission batch.</summary>
    public Guid SubmissionId { get; set; }

    /// <summary>Telegram file id as received by admin bot (when admin received the receipt).</summary>
    public string? AdminFileId { get; set; }

    /// <summary>Telegram file id as received by client bot (when client received the receipt).</summary>
    public string? ClientFileId { get; set; }

    /// <summary>Raw file bytes stored directly in DB.</summary>
    public byte[]? FileContent { get; set; }

    /// <summary>MIME type reported by Telegram (usually image/jpeg).</summary>
    public string MimeType { get; set; } = string.Empty;

    /// <summary>File size in bytes as reported by Telegram.</summary>
    public long SizeBytes { get; set; }

    /// <summary>Ordering within the album.</summary>
    public int SortOrder { get; set; }
}
