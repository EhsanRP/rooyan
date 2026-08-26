using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// Platform-scoped service-owner identity (spec §5.1).
/// The human(s) who operate the SaaS platform itself.
/// </summary>
/// <remarks>Platform scope: NOT tenant-scoped, NOT soft-deleted ( IsActive flag instead).</remarks>
public class PlatformOwner : BaseEntity
{
    /// <summary>Telegram user id of the platform owner; unique.</summary>
    public long TelegramUserId { get; set; }

    /// <summary>Telegram @username at provisioning time (informational).</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Human-friendly display name shown in owner-bot menus.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Whether this identity may use the Service Owner Bot. Deactivate instead of deleting.</summary>
    public bool IsActive { get; set; } = true;
}
