namespace RooyanEventHandler.Contracts.Settings;

/// <summary>
/// Typed view of the per-bot configurable settings (spec §8.2, §13).
/// Defaults live in configuration JSON; values here override per bot.
/// </summary>
public sealed class BotSettingsDto
{
    /// <summary>Invoice validity window in minutes.</summary>
    public int InvoiceValidInMinutes { get; set; } = 60;

    /// <summary>Warning lead time before invoice expiry, in minutes.</summary>
    public int InvoiceExpirationWarningInMinutes { get; set; } = 15;

    /// <summary>Hours before event start for the reminder notification.</summary>
    public int EventReminderHours { get; set; } = 24;

    /// <summary>Whether NewEvent notifications are sent to eligible users.</summary>
    public bool NotifyOnNewEvent { get; set; } = true;
}
