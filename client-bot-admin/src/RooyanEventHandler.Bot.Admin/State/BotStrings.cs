using System.Text.Json;
using Microsoft.Extensions.FileProviders;

namespace RooyanEventHandler.Bot.Admin.State;

/// <summary>
/// Persian UI strings loaded from <c>Resources/BotStrings.fa.json</c> so text
/// edits never require recompiling flows. Values are format templates —
/// <see cref="Get"/> applies positional arguments via string.Format.
/// Missing keys fail soft: the key itself is returned.
/// </summary>
public static class BotStrings
{
    private static readonly Lazy<Dictionary<string, string>> Cache = new(Load);

    /// <summary>Resolves a template and formats it with the supplied arguments.</summary>
    /// <param name="key">Stable string key.</param>
    /// <param name="args">Positional format arguments ({0}, {1}…).</param>
    public static string Get(string key, params object[] args)
    {
        var template = Cache.Value.TryGetValue(key, out var value) ? value : key;
        return args.Length == 0 ? template : string.Format(template, args);
    }

    private static Dictionary<string, string> Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Resources", "BotStrings.fa.json");
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var result = new Dictionary<string, string>();
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                result[prop.Name] = prop.Value.GetString() ?? prop.Name;
            }
            return result;
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>Shared rendering helpers for the admin bot.</summary>
public static class Ui
{
    /// <summary>Formats Rial amounts with thousand separators.</summary>
    /// <param name="rial">Amount in Rial.</param>
    public static string FormatPrice(long rial) => rial.ToString("N0");
}
