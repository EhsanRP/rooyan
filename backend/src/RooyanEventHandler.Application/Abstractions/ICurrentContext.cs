using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Abstractions;

/// <summary>
/// Server-resolved identity of the caller for the current request (spec §4, §23).
/// Populated by authentication handlers — NEVER from client-supplied body fields.
/// </summary>
public interface ICurrentContext
{
    /// <summary>True when the caller is platform-scope (owner bot / web admin).</summary>
    bool IsPlatformScope { get; }

    /// <summary>Tenant resolved from the authenticated bot credential; null on platform scope.</summary>
    Guid? BotInstanceId { get; }

    /// <summary>Kind of actor performing the request.</summary>
    ActorType ActorType { get; }

    /// <summary>Actor id within its type: PlatformAdminUser id / BotAdmin id / BotUser id / PlatformOwner id.</summary>
    string? ActorId { get; }

    /// <summary>Telegram user id of the actor when available.</summary>
    long? TelegramUserId { get; }
}
