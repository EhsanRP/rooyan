using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// Append-only audit record for business state changes AND failed change
/// attempts (spec §5.8, §22). Rows are never updated or soft-deleted.
/// </summary>
/// <remarks>
/// Intentionally does NOT inherit <see cref="Common.BaseEntity"/>: audit rows
/// have no UpdatedAt/DeletedAt semantics — only an immutable Timestamp.
/// Secrets, tokens, and receipt contents must never be written here.
/// </remarks>
public class AuditLog
{
    /// <summary>Primary key.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Tenant when the action is bot-scoped; null for platform actions.</summary>
    public Guid? BotInstanceId { get; set; }

    /// <summary>Kind of actor.</summary>
    public ActorType ActorType { get; set; }

    /// <summary>Actor's id within its type (PlatformOwner id / BotAdmin id / BotUser id…).</summary>
    public string? ActorId { get; set; }

    /// <summary>Action name, e.g. <c>Payment.Approve</c>.</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>Entity type affected, e.g. <c>Payment</c>.</summary>
    public string EntityType { get; set; } = string.Empty;

    /// <summary>Affected entity id.</summary>
    public string? EntityId { get; set; }

    /// <summary>Success or failure outcome.</summary>
    public AuditStatus Status { get; set; }

    /// <summary>Reason when Status = Failure.</summary>
    public string? FailureReason { get; set; }

    /// <summary>Free-form metadata (JSON) with no sensitive values.</summary>
    public string? MetadataJson { get; set; }

    /// <summary>Immutable UTC timestamp of the attempt.</summary>
    public DateTimeOffset Timestamp { get; set; }
}
