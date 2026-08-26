using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// Manual payment verification for one invoice (spec §5.5, §9.3).
/// 1:1 with the invoice (unique InvoiceId) so approve/reject are idempotent:
/// transitions only occur from <see cref="PaymentStatus.ReceiptSubmitted"/>.
/// </summary>
public class Payment : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Parent registration.</summary>
    public Guid RegistrationId { get; set; }

    /// <summary>Billed invoice; unique across payments.</summary>
    public Guid InvoiceId { get; set; }

    /// <summary>Amount expected/paid (Rial snapshot from the invoice).</summary>
    public long Amount { get; set; }

    /// <summary>Verification state.</summary>
    public PaymentStatus Status { get; set; } = PaymentStatus.AwaitingReceipt;

    /// <summary>When the first receipt batch arrived.</summary>
    public DateTimeOffset? SubmittedAt { get; set; }

    /// <summary>Approval timestamp.</summary>
    public DateTimeOffset? ApprovedAt { get; set; }

    /// <summary>Rejection timestamp.</summary>
    public DateTimeOffset? RejectedAt { get; set; }

    /// <summary>Admin-provided rejection reason delivered to the user.</summary>
    public string? RejectionReason { get; set; }

    /// <summary>Admin who reviewed (approve or reject).</summary>
    public Guid? ReviewedByAdminId { get; set; }

    // Navigation ------------------------------------------------------------

    /// <summary>Receipt batches submitted for this payment.</summary>
    public List<PaymentReceiptSubmission> Submissions { get; set; } = [];
}
