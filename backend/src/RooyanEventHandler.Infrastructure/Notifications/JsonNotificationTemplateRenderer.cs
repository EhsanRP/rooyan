using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using RooyanEventHandler.Application.Abstractions;

namespace RooyanEventHandler.Infrastructure.Notifications;

/// <summary>
/// Resolves notification templates from JSON files under
/// <c>Resources/Messages/{locale}/{key}.json</c>, copied to output at build
/// (spec §12). Only <c>fa</c> exists today by product decision.
/// Template shape: { "text": "... {{Placeholder}} ..." }.
/// Missing templates fail soft: the key itself is returned so delivery never crashes.
/// </summary>
public sealed class JsonNotificationTemplateRenderer : INotificationTemplateRenderer
{
    private readonly ConcurrentDictionary<(string Locale, string Key), string?> _cache = new();
    private readonly string _rootPath;

    /// <summary>Builds the renderer over a physical root path (content root of the host).</summary>
    /// <param name="rootPath">Folder that CONTAINS the Resources directory.</param>
    public JsonNotificationTemplateRenderer(string rootPath)
    {
        _rootPath = Path.Combine(rootPath, "Resources", "Messages");
    }

    /// <inheritdoc />
    public string Render(string key, string locale, IReadOnlyDictionary<string, string> placeholders)
    {
        var template = _cache.GetOrAdd((locale, key), LoadTemplate);

        if (template is null)
        {
            return key; // Fail-safe; logged upstream when it happens.
        }

        foreach (var (name, value) in placeholders)
        {
            template = template.Replace($"{{{{{name}}}}}", value);
        }

        return template;
    }

    /// <summary>Loads and caches one template file; null when missing.</summary>
    private string? LoadTemplate((string Locale, string Key) cacheKey)
    {
        var path = Path.Combine(_rootPath, cacheKey.Locale, $"{cacheKey.Key}.json");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.TryGetProperty("text", out var text) ? text.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
