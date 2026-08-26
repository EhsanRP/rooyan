using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// Platform-level web/controller admin account (spec §5.8).
/// Separate from Telegram identities; used only for /api/auth/login + platform endpoints.
/// </summary>
/// <remarks>Password stored via proven hasher (Identity PasswordHasher) — never plaintext (spec §23).</remarks>
public class PlatformAdminUser : BaseEntity
{
    /// <summary>Unique login username.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Hashed password (PBKDF2, Identity v3 format).</summary>
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>Deactivated accounts cannot log in.</summary>
    public bool IsActive { get; set; } = true;
}
