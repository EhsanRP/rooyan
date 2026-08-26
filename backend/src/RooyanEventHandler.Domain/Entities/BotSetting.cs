using System.Text.Json;
using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// One per-bot editable setting (spec §5.7). Only settings intentionally made
/// configurable live here; access goes through typed services, never raw strings.
/// </summary>
/// <remarks>
/// Defaults come from configuration JSON (appsettings section "BotSettingDefaults")
/// and are overridable per bot. See <c>Infrastructure/Settings/BotSettingsService.cs</c>.
/// </remarks>
public class BotSetting : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Typed setting key, e.g. <c>Invoice.ValidInMinutes</c>.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>JSON-encoded value so any shape can be stored.</summary>
    public string ValueJson { get; set; } = "null";

    /// <summary>Last admin who changed the value (audit).</summary>
    public Guid? UpdatedByAdminId { get; set; }

    /// <summary>
    /// Deserializes <see cref="ValueJson"/> into the requested type.
    /// </summary>
    /// <typeparam name="T">Expected setting type.</typeparam>
    /// <returns>The deserialized value, or default when the JSON is null.</returns>
    public T? GetValue<T>() =>
        ValueJson == "null" ? default : JsonSerializer.Deserialize<T>(ValueJson);
}
