using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// Internal backend-API credential for one BotInstance (spec §4, §23).
/// The Telegram Bot Token is never used as an API credential — this is the
/// secret the deployed customer-bot process presents to the central API,
/// which then derives the tenant server-side.
/// </summary>
public class BotCredential : BaseEntity
{
    /// <summary>Tenant this credential authenticates for. One active credential per bot normally.</summary>
    public Guid BotInstanceId { get; set; }

    /// <summary>Public client identifier; globally unique.</summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>
    /// Hashed client secret (PBKDF2 via ASP.NET Identity hasher).
    /// Plaintext secret is shown exactly once at creation/rotation and never stored.
    /// </summary>
    public string SecretHash { get; set; } = string.Empty;

    /// <summary>Only active credentials authenticate.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>When the secret was last rotated (audit information).</summary>
    public DateTimeOffset? LastRotatedAt { get; set; }
}
