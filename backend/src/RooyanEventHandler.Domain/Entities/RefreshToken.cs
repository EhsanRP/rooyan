using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// Server-side refresh token for platform admins enabling revocation (spec §5.8).
/// Only the SHA-256 hash of the token is stored.
/// </summary>
public class RefreshToken : BaseEntity
{
    /// <summary>Owning platform admin.</summary>
    public Guid PlatformAdminUserId { get; set; }

    /// <summary>SHA-256 hash of the opaque token presented by clients.</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>UTC expiry.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Set on logout/rotation; expired+revoked tokens are rejected.</summary>
    public DateTimeOffset? RevokedAt { get; set; }
}
