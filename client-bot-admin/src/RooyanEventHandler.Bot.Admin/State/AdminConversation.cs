using System.Collections.Concurrent;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Contracts.Payments;
using RooyanEventHandler.Contracts.Registrations;

namespace RooyanEventHandler.Bot.Admin.State;

/// <summary>Steps of the admin conversation state machine (spec §11.1/§11.3–11.5, §13).</summary>
public enum AdminStep
{
    /// <summary>No active flow.</summary>
    None,

    // ---- Create-event wizard (§11.1) ----
    /// <summary>Event name.</summary>
    EvtName,
    /// <summary>Description text.</summary>
    EvtDesc,
    /// <summary>Capacity; «00» = unlimited.</summary>
    EvtCapacity,
    /// <summary>Price per person, Rial.</summary>
    EvtPrice,
    /// <summary>Date display text.</summary>
    EvtDate,
    /// <summary>Time display text.</summary>
    EvtTime,
    /// <summary>Location text.</summary>
    EvtLocation,
    /// <summary>Poster photo or «رد» to skip.</summary>
    EvtPoster,
    /// <summary>Number of guide sections.</summary>
    EvtGuideCount,
    /// <summary>Current guide's title.</summary>
    GuideTitle,
    /// <summary>Current guide's body.</summary>
    GuideContent,

    // ---- Edit-event wizard (separate from create) ----
    /// <summary>Edit: select field to change.</summary>
    EditSelectField,    /// <summary>Edit: event name.</summary>
    EditEvtName,
    /// <summary>Edit: description.</summary>
    EditEvtDesc,
    /// <summary>Edit: capacity.</summary>
    EditEvtCapacity,
    /// <summary>Edit: price.</summary>
    EditEvtPrice,
    /// <summary>Edit: date.</summary>
    EditEvtDate,
    /// <summary>Edit: time.</summary>
    EditEvtTime,
    /// <summary>Edit: location.</summary>
    EditEvtLocation,
    /// <summary>Edit: poster photo or skip.</summary>
    EditEvtPoster,
    /// <summary>Guide add: awaiting title.</summary>
    GuideAddTitle,
    /// <summary>Guide add: awaiting body.</summary>
    GuideAddContent,
    /// <summary>Guide edit: awaiting new title.</summary>
    GuideEditTitle,
    /// <summary>Guide edit: awaiting new body.</summary>
    GuideEditContent,

    // ---- Reviews ----
    /// <summary>Awaiting rejection reason for a payment.</summary>
    PayRejectReason,

    // ---- Broadcasts (§11.4/§11.5) ----
    /// <summary>Awaiting broadcast text; target stored separately.</summary>
    BcastText,
    /// <summary>Broadcast composed; waiting on Confirm callback.</summary>
    BcastConfirm,

    // ---- Participants (§11.3) ----
    /// <summary>Awaiting search term for participant lookup.</summary>
    PartSearchTerm,

    // ---- Settings flows (§13) ----
    /// <summary>Payment-method wizard: title.</summary>
    PayAddTitle,
    /// <summary>Payment-method wizard: bank.</summary>
    PayAddBank,
    /// <summary>Payment-method wizard: card.</summary>
    PayAddCard,
    /// <summary>Contact wizard: awaiting value (type already chosen).</summary>
    ContactValue,
    /// <summary>Channel wizard: title.</summary>
    ChannelTitle,
    /// <summary>Channel wizard: url.</summary>
    ChannelUrl,
    /// <summary>Invoice validity minutes prompt.</summary>
    SetValidMin,
    /// <summary>Warning minutes prompt.</summary>
    SetWarnMin,
    /// <summary>Reminder hours prompt.</summary>
    SetRemHours,

    // ---- Admin accounts (§3/§5.2) ----
    /// <summary>New admin: Telegram id prompt.</summary>
    AdminAddTgId,
    /// <summary>New admin: username prompt.</summary>
    AdminAddUsername,
    /// <summary>Existing admin: username edit prompt.</summary>
    AdminEditUsername,

    // ---- Discounts (§8.3) ----
    /// <summary>Discount code prompt.</summary>
    DiscCode,
    /// <summary>Value type chosen via inline buttons.</summary>
    DiscValueTypeChoice,
    /// <summary>Discount value prompt.</summary>
    DiscValue,
    /// <summary>Personal target prompt (telegram id or @username).</summary>
    DiscTarget
}

/// <summary>Per-chat admin conversation with list caches so inline callbacks stay short.</summary>
public sealed class AdminConversation
{
    /// <summary>Current step.</summary>
    public AdminStep Step { get; set; } = AdminStep.None;

    // Create-event draft ---------------------------------------------------
    /// <summary>Draft event name.</summary>
    public string DraftName { get; set; } = string.Empty;

    /// <summary>Draft description plain text.</summary>
    public string DraftDesc { get; set; } = string.Empty;

    /// <summary>Telegram formatting entities captured from the description message.</summary>
    public string? DraftDescEntitiesJson { get; set; }

    /// <summary>Draft capacity (null = unlimited).</summary>
    public int? DraftCapacity { get; set; }

    /// <summary>Draft price per person.</summary>
    public long DraftPrice { get; set; }

    /// <summary>Draft date text.</summary>
    public string DraftDate { get; set; } = string.Empty;

    /// <summary>Draft time text.</summary>
    public string DraftTime { get; set; } = string.Empty;

    /// <summary>Draft location.</summary>
    public string DraftLocation { get; set; } = string.Empty;

    /// <summary>Draft poster file id for admin bot.</summary>
    public string? DraftPosterAdminFileId { get; set; }

    /// <summary>Draft poster file id for client bot.</summary>
    public string? DraftPosterClientFileId { get; set; }

    /// <summary>How many guide sections the admin declared.</summary>
    public int GuideCount { get; set; }

    /// <summary>Guides captured so far.</summary>
    public List<GuideSectionDto> Guides { get; } = [];

    /// <summary>Title of the guide currently being typed.</summary>
    public string CurrentGuideTitle { get; set; } = string.Empty;

    // Review targets ---------------------------------------------------------
    /// <summary>Payment chosen for rejection.</summary>
    public Guid RejectPaymentId { get; set; }

    /// <summary>Participant chosen for removal (registration-participant id).</summary>
    public Guid RemovalTargetId { get; set; }

    // Broadcast -----------------------------------------------------------------
    /// <summary>Composed broadcast text.</summary>
    public string BcastText { get; set; } = string.Empty;

    /// <summary>Broadcast audience: 0=AllUsers, 1=EventParticipants.</summary>
    public int BcastType { get; set; }

    /// <summary>Target event when Type=1.</summary>
    public Guid BcastEventId { get; set; }

    /// <summary>Recipient count from preview.</summary>
    public int BcastPreviewCount { get; set; }

    // Settings drafts -----------------------------------------------------
    /// <summary>Payment wizard: title.</summary>
    public string DraftPayTitle { get; set; } = string.Empty;

    /// <summary>Payment wizard: bank.</summary>
    public string DraftPayBank { get; set; } = string.Empty;

    /// <summary>Contact type chosen via inline buttons (0..6).</summary>
    public int ContactType { get; set; }

    /// <summary>Channel wizard: title.</summary>
    public string DraftChannelTitle { get; set; } = string.Empty;

    /// <summary>Current settings cache for the invoice/notification wizard.</summary>
    public RooyanEventHandler.Contracts.Settings.BotSettingsDto? SettingsCache { get; set; }

    // Admin accounts ------------------------------------------------------
    /// <summary>New admin Telegram id captured during add flow.</summary>
    public long NewAdminTgId { get; set; }

    /// <summary>Admin id targeted for username edit.</summary>
    public Guid EditAdminId { get; set; }

    // List caches ------------------------------------------------------------
    /// <summary>Last events page cache → short callbacks.</summary>
    public List<EventSummaryDto> EventCache { get; set; } = [];

    /// <summary>Index of event being edited in EventCache.</summary>
    public int EditingEventIndex { get; set; } = -1;

    /// <summary>Index of the event whose guides are open (into EventCache).</summary>
    public int GuideEventIdx { get; set; } = -1;

    /// <summary>Guides cache for the open event (short callbacks).</summary>
    public List<GuideSectionViewDto> GuideCache { get; set; } = [];

    /// <summary>Index into GuideCache of the guide being viewed/edited.</summary>
    public int EditingGuideIndex { get; set; } = -1;

    /// <summary>Draft guide title captured during add flow.</summary>
    public string DraftGuideTitle { get; set; } = string.Empty;

    /// <summary>Current edit step (1-5).</summary>
    public int EditStep { get; set; } = 0;

    /// <summary>Total edit steps (5).</summary>
    public int EditTotalSteps { get; set; } = 5;

    /// <summary>Last pending-payments cache.</summary>
    public List<PendingPaymentDto> PayCache { get; set; } = [];

    /// <summary>Last participants cache for the open event.</summary>
    public List<EventParticipantDto> PartCache { get; set; } = [];

    /// <summary>Event whose participants are being managed.</summary>
    public Guid PartsEventId { get; set; }

    /// <summary>Index into EventCache of the event whose participants are open (for Back nav).</summary>
    public int PartsEventIdx { get; set; } = -1;

    /// <summary>Payment-method admin rows cache.</summary>
    public List<PaymentMethodAdminDto> PayAdminCache { get; set; } = [];

    /// <summary>Channel admin rows cache.</summary>
    public List<ChannelAdminDto> ChannelCache { get; set; } = [];

    // Discount draft -------------------------------------------------------
    /// <summary>0 = public (global), 1 = personal.</summary>
    public int DiscScope { get; set; }

    /// <summary>True = percentage, false = fixed Rial.</summary>
    public bool DiscIsPercent { get; set; }

    /// <summary>Discount code being created.</summary>
    public string DiscCode { get; set; } = string.Empty;

    /// <summary>Discount amount (percent or Rial).</summary>
    public long DiscValue { get; set; }

    /// <summary>Personal target (telegram id text or @username).</summary>
    public string DiscTarget { get; set; } = string.Empty;

    /// <summary>Discount list cache.</summary>
    public List<DiscountDto> DiscountCache { get; set; } = [];

    // Payment history caches ------------------------------------------------
    /// <summary>Events cache for payment history flow.</summary>
    public List<EventSummaryDto> HistoryEventCache { get; set; } = [];

    /// <summary>Participants cache for payment history flow.</summary>
    public List<EventParticipantDto> HistoryPartCache { get; set; } = [];

    /// <summary>Event id for history participants flow.</summary>
    public Guid HistoryEventId { get; set; }
}

/// <summary>In-memory per-chat store; restart clears flows (all cancelable).</summary>
public sealed class AdminConversationStore
{
    private readonly ConcurrentDictionary<long, AdminConversation> _conversations = new();

    /// <summary>Gets or creates the conversation for a chat.</summary>
    /// <param name="chatId">Telegram chat id.</param>
    public AdminConversation For(long chatId) => _conversations.GetOrAdd(chatId, _ => new AdminConversation());

    /// <summary>Drops the conversation (Cancel semantics).</summary>
    /// <param name="chatId">Telegram chat id.</param>
    public void Clear(long chatId) => _conversations.TryRemove(chatId, out _);
}

/// <summary>
/// Gatekeeper that caches positive admin checks only.
/// Negative results are NOT cached so a user who becomes admin later
/// will be recognized on the next check.
/// </summary>
public sealed class AdminGate(AdminApi api)
{
    private readonly HashSet<long> _admins = [];

    /// <summary>
    /// Returns true when the acting Telegram id belongs to an active admin of this tenant.
    /// </summary>
    public async Task<bool> IsAdminAsync(long telegramUserId, CancellationToken ct = default)
    {
        if (_admins.Contains(telegramUserId))
        {
            return true;
        }

        var me = await api.GetAsync<AdminMeDto>("api/admin/me",
            actorTelegramId: telegramUserId, isAdmin: true);

        var ok = me is { IsAdmin: true };
        if (ok) _admins.Add(telegramUserId);
        return ok;
    }

    /// <summary>
    /// Invalidate cache for a specific user (call after admin role changes).
    /// </summary>
    public void Invalidate(long telegramUserId) => _admins.Remove(telegramUserId);
}



