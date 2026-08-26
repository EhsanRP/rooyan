using System.Text.Json;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Common;

/// <summary>
/// Helper for writing append-only audit rows (spec §22): every state-changing
/// POST/PATCH records success AND failure attempts.
/// </summary>
public static class AuditWriter
{
    /// <summary>
    /// Adds an audit record to the context's change tracker (saved with the same transaction).
    /// </summary>
    /// <param name="db">Database facade.</param>
    /// <param name="now">Current UTC time provider value.</param>
    /// <param name="botInstanceId">Tenant or null on platform scope.</param>
    /// <param name="actorType">Who acted.</param>
    /// <param name="actorId">Actor id string form.</param>
    /// <param name="action">Action name, e.g. "Payment.Approve".</param>
    /// <param name="entityType">Affected entity type name.</param>
    /// <param name="entityId">Affected entity id.</param>
    /// <param name="success">Outcome flag.</param>
    /// <param name="failureReason">Reason when failed.</param>
    /// <param name="metadata">Optional metadata object (serialized, must not contain secrets).</param>
    public static void Add(
        IAppDbContext db,
        DateTimeOffset now,
        Guid? botInstanceId,
        ActorType actorType,
        string? actorId,
        string action,
        string entityType,
        object? entityId,
        bool success,
        string? failureReason = null,
        object? metadata = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            BotInstanceId = botInstanceId,
            ActorType = actorType,
            ActorId = actorId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId?.ToString(),
            Status = success ? AuditStatus.Success : AuditStatus.Failure,
            FailureReason = failureReason,
            MetadataJson = metadata is null ? null : JsonSerializer.Serialize(metadata),
            Timestamp = now
        });
    }
}
