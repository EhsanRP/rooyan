using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// Platform-wide key/value setting (spec phase G2): rows are edited ONLY by
/// platform scope (owner-bot menu / owner API). Stable key contract:
/// <c>Registrations.AfterExpiry</c> = "allowed" | "blocked".
/// </summary>
public class PlatformSetting : BaseEntity
{
    /// <summary>Stable unique setting key, e.g. <c>Registrations.AfterExpiry</c>.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Setting value; interpretation is per-key.</summary>
    public string Value { get; set; } = string.Empty;
}
