using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>An admin's pending decision request to edit a registration's participants (spec §9.2).</summary>
/// <remarks>
/// First VALID approval wins — concurrent approvals fail idempotently because
/// the transition from <see cref="RegistrationEditRequestStatus.Pending"/> is guarded
/// by an optimistic-concurrency token in the database. Owner decision: at most
/// ONE pending request per registration at a time.
/// </remarks>
public class RegistrationEditRequest : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Target registration.</summary>
    public Guid RegistrationId { get; set; }

    /// <summary>BotUser who requested the edit.</summary>
    public Guid RequestedByBotUserId { get; set; }

    /// <summary>Review state.</summary>
    public RegistrationEditRequestStatus Status { get; set; } = RegistrationEditRequestStatus.Pending;

    /// <summary>Snapshot of participant rows before the change.</summary>
    public string OldPayloadJson { get; set; } = string.Empty;

    /// <summary>Proposed participant rows after the change.</summary>
    public string NewPayloadJson { get; set; } = string.Empty;

    /// <summary>Admin who reviewed; null while pending.</summary>
    public Guid? ReviewedByAdminId { get; set; }

    /// <summary>Review timestamp; null while pending.</summary>
    public DateTimeOffset? ReviewedAt { get; set; }

    /// <summary>Required reason when rejected.</summary>
    public string? RejectReason { get; set; }
}
