namespace RooyanEventHandler.Application.Abstractions;

/// <summary>
/// Resolves notification message templates from JSON resources (spec §12).
/// Implementation reads <c>Resources/Messages/{locale}/{key}.json</c>.
/// </summary>
public interface INotificationTemplateRenderer
{
    /// <summary>
    /// Renders a template with placeholder substitution.
    /// </summary>
    /// <param name="key">Stable NotificationKey, e.g. <c>InvoiceExpiring</c>.</param>
    /// <param name="locale">Locale folder, currently always <c>fa</c>.</param>
    /// <param name="placeholders">Placeholder name → value map.</param>
    /// <returns>Rendered message text; the raw key when template missing (fail-safe).</returns>
    string Render(string key, string locale, IReadOnlyDictionary<string, string> placeholders);
}
