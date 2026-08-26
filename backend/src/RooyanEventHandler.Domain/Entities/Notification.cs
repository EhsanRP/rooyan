using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// A queued system notification resolved from a JSON template by
/// <see cref="NotificationKey"/> (spec §12). Workers deliver due rows.
/// </summary>
public class Notification : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Stable template key, e.g. <c>InvoiceExpiring</c>; maps to Resources/Messages/fa/&lt;key&gt;.json.</summary>
    public string NotificationKey { get; set; } = string.Empty;

    /// <summary>Audience selector.</summary>
    public RecipientScopeType RecipientScope { get; set; }

    /// <summary>Scope-dependent id: BotUser id, Event id, or null for AllAdmins.</summary>
    public Guid? RecipientId { get; set; }

    /// <summary>Template placeholder values (JSON object).</summary>
    public string PayloadJson { get; set; } = "{}";

    /// <summary>Delivery state.</summary>
    public NotificationStatus Status { get; set; } = NotificationStatus.Scheduled;

    /// <summary>UTC moment the row becomes eligible for delivery.</summary>
    public DateTimeOffset ScheduledAt { get; set; }

    /// <summary>Filled when delivered.</summary>
    public DateTimeOffset? SentAt { get; set; }

    /// <summary>Reason when permanently failed after retries.</summary>
    public string? FailureReason { get; set; }
}
