using System.Collections.Concurrent;
using Telegram.Bot.Types;
using RooyanEventHandler.Bot.ApiClient;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Contracts.Registrations;

namespace RooyanEventHandler.Bot.State;

/// <summary>One user's position inside a multi-step conversation (spec §9.1 flow states).</summary>
public sealed class Conversation
{
    /// <summary>Current step.</summary>
    public FlowStep Step { get; set; } = FlowStep.None;

    /// <summary>Event being registered for.</summary>
    public Guid EventId { get; set; }

    /// <summary>Main participant collected so far.</summary>
    public ParticipantInputDto? Main { get; set; }

    /// <summary>Companions collected so far.</summary>
    public List<ParticipantInputDto> Companions { get; } = [];

    /// <summary>Pending registration id after the start step.</summary>
    public Guid RegistrationId { get; set; }

    /// <summary>Pending invoice id.</summary>
    public Guid InvoiceId { get; set; }

    /// <summary>How many companions the user declared.</summary>
    public int ExpectedCompanions { get; set; }

    /// <summary>Draft first name of the companion currently being entered.</summary>
    public string CompanionDraftFirstName { get; set; } = string.Empty;

    /// <summary>Current page of the user's event list (server-side pagination).</summary>
    public int EventsPage { get; set; } = 1;

    /// <summary>Telegram message id of the last inline menu — deleted on navigation (spec §10).</summary>
    public int? LastMenuMessageId { get; set; }

    /// <summary>Event detail cache for the currently-open event screen.</summary>
    public EventDetailDto? OpenEvent { get; set; }

    /// <summary>Message ids to clean up on navigation (spec §10).</summary>
    public List<int> Trail { get; } = [];
}

/// <summary>All supported conversation steps of the customer bot.</summary>
public enum FlowStep
{
    /// <summary>No active conversation.</summary>
    None,

    /// <summary>Awaiting main participant first name.</summary>
    MainFirstName,

    /// <summary>Awaiting main participant last name.</summary>
    MainLastName,

    /// <summary>Awaiting main participant phone.</summary>
    MainPhone,

    /// <summary>Awaiting companion count decision (0..N).</summary>
    CompanionsCount,

    /// <summary>Awaiting companion name line.</summary>
    CompanionName,

    /// <summary>Awaiting companion last name.</summary>
    CompanionLastName,

    /// <summary>Awaiting companion phone.</summary>
    CompanionPhone,

    /// <summary>Awaiting confirmation of calculated amount.</summary>
    Confirm,

    /// <summary>Awaiting optional discount code or skip.</summary>
    Discount,

    /// <summary>Awaiting receipt photo(s).</summary>
    Receipt,

    /// <summary>Admin: awaiting rejection reason text for a payment.</summary>
    AdminRejectReason
}

/// <summary>
/// In-memory per-user conversation store. Restarting the bot clears state —
/// acceptable because every flow is cancellable and restartable by design.
/// </summary>
public sealed class ConversationStore
{
    private readonly ConcurrentDictionary<long, Conversation> _conversations = new();

    /// <summary>Gets or creates the conversation for a chat.</summary>
    /// <param name="chatId">Telegram chat id.</param>
    public Conversation For(long chatId) => _conversations.GetOrAdd(chatId, _ => new Conversation());

    /// <summary>Drops the conversation entirely (Cancel semantics, spec §10).</summary>
    /// <param name="chatId">Telegram chat id.</param>
    public void Clear(long chatId) => _conversations.TryRemove(chatId, out _);
}

/// <summary>Shared rendering helpers for keyboards and event cards.</summary>
public static class Ui
{
    /// <summary>Renders an event summary card in Persian UI language.</summary>
    /// <param name="e">Event detail DTO from the backend.</param>
    public static string EventCard(EventDetailDto e)
    {
        var status = e.IsRegistrationOpen ? "🟢 ثبت‌نام باز است" : $"🔴 {ReasonText(e.UnavailableReason)}";
        return $"""
                📅 {e.Name}
                ─────────────
                🗓 تاریخ: {e.DateText} — ساعت {e.TimeText}
                📍 مکان: {e.LocationText}
                💵 قیمت: {FormatPrice(e.PriceRial)} ریال
                👥 ظرفیت: {(e.IsUnlimitedCapacity ? "نامحدود" : $"{e.OccupiedCount}/{e.Capacity}")}
                ─────────────
                {status}
                """;
    }

    /// <summary>Maps machine reasons to Persian explanations (spec §11.2 step 1).</summary>
    public static string ReasonText(string? reason) => reason switch
    {
        "EventFull" => "ظرفیت تکمیل است",
        "EventCancelled" => "رویداد لغو شده است",
        "EventCompleted" => "رویداد به پایان رسیده است",
        "InsufficientRemainingCapacity" => "ظرفیت کافی برای این تعداد نیست",
        _ => "ثبت‌نام در دسترس نیست"
    };

    /// <summary>Formats Rial amounts with thousand separators.</summary>
    public static string FormatPrice(long rial) => rial.ToString("N0");

    /// <summary>
    /// Splits a single-line "first... last" full name: the last whitespace-separated
    /// token is the last name, everything before it is the first name.
    /// Returns a null last name when there is only one token.
    /// </summary>
    public static (string First, string? Last) SplitFullName(string text)
    {
        var parts = text.Split([' ', '　', '\t'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => (string.Empty, null),
            1 => (parts[0], null),
            _ => (string.Join(' ', parts[..^1]), parts[^1])
        };
    }
}
