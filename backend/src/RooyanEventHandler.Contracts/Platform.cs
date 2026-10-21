using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Contracts.Platform;

// NOTE: Platform management DTOs are intentionally thin records — the owner bot
// renders them directly. Mutations use dedicated request records below.

/// <summary>Brief bot row for platform listings (spec §16).</summary>
public sealed record BotInstanceSummaryDto(
    Guid Id,
    string Name,
    string CustomerUsername,
    long CustomerTelegramUserId,
    string BotUsername,
    BotInstanceStatus Status,
    string? PlanName,
    SubscriptionStatus? SubscriptionStatus,
    DateTimeOffset? SubscriptionEndsAt,
    bool OnTrialPlan);

/// <summary>Create/attach a new customer bot (spec §14).</summary>
public sealed class ProvisionBotRequest
{
    /// <summary>Internal name for listings.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Customer owner Telegram username.</summary>
    public string CustomerUsername { get; set; } = string.Empty;

    /// <summary>Customer owner Telegram numeric id.</summary>
    public long CustomerTelegramUserId { get; set; }

    /// <summary>The Telegram bot token obtained from BotFather.</summary>
    public string BotToken { get; set; } = string.Empty;

    /// <summary>Initial plan code to subscribe (e.g. TRIAL or FREE).</summary>
    public string InitialPlanCode { get; set; } = "TRIAL";
}

/// <summary>Change a bot's activation state.</summary>
public sealed record SetBotStatusRequest(BotInstanceStatus Status);

/// <summary>Replace a bot's Telegram token (e.g. after BotFather revocation).</summary>
public sealed record RotateBotTokenRequest(string BotToken);

/// <summary>Edit bot metadata.</summary>
public sealed record UpdateBotRequest(string Name);

/// <summary>Plan row.</summary>
public sealed record PlanDto(
    Guid Id,
    string Name,
    string Code,
    long PriceRial,
    int BillingPeriodDays,
    PlanType Type,
    bool IsActive);

/// <summary>Create/edit plan payload.</summary>
public sealed class UpsertPlanRequest
{
    /// <summary>Display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Unique code.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Price per period, Rial.</summary>
    public long PriceRial { get; set; }

    /// <summary>Period length days (trial duration when Type=Trial).</summary>
    public int BillingPeriodDays { get; set; }

    /// <summary>Free / Trial / Paid.</summary>
    public PlanType Type { get; set; }

    /// <summary>Active flag.</summary>
    public bool IsActive { get; set; } = true;
}

/// <summary>Feature switch/limit row of a plan.</summary>
public sealed record PlanFeatureDto(
    Guid Id,
    string FeatureKey,
    bool IsEnabled,
    long? LimitValue);

/// <summary>Set feature state payload.</summary>
public sealed record SetPlanFeatureRequest(bool IsEnabled, long? LimitValue);

/// <summary>Subscription row for listings.</summary>
public sealed record SubscriptionDto(
    Guid Id,
    Guid BotInstanceId,
    string PlanName,
    SubscriptionStatus Status,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    DateTimeOffset GraceEndsAt);

/// <summary>Create/renew subscription payload (spec §14).</summary>
public sealed class UpsertSubscriptionRequest
{
    /// <summary>Target bot.</summary>
    public Guid BotInstanceId { get; set; }

    /// <summary>Plan code to subscribe to.</summary>
    public string PlanCode { get; set; } = string.Empty;

    /// <summary>Optional custom start (defaults to now).</summary>
    public DateTimeOffset? StartsAt { get; set; }
}

// ─── Owner-bot overview + quota adjustments ───────────────────────────────

/// <summary>
/// One customer "group" (admin bot + its paired client bot, spec §16 owner bot).
/// The subscription lives on the ADMIN row; the client's plan expiry is
/// evaluated from it. Usage counts cover the CURRENT subscription period.
/// </summary>
public sealed record BotGroupOverviewDto(
    Guid AdminBotId,
    string? AdminBotUsername,
    BotInstanceStatus AdminBotStatus,
    Guid? ClientBotId,
    string? ClientBotUsername,
    BotInstanceStatus? ClientBotStatus,
    string CustomerUsername,
    string? PlanName,
    string? PlanCode,
    SubscriptionStatus? SubscriptionStatus,
    DateTimeOffset? SubscriptionStartsAt,
    DateTimeOffset? SubscriptionEndsAt,
    long PeriodEventsHeld,
    long PeriodConfirmedParticipants);

/// <summary>Signed quota adjustments for a bot's current subscription.</summary>
/// <remarks>Deltas may be negative (decrease); server clamps so no extra field
/// ever goes below zero. Days shift EndsAt/GraceEndsAt by the same delta.</remarks>
public sealed record AdjustSubscriptionQuotaRequest(long DaysDelta, long EventsDelta, long ParticipantsDelta);

/// <summary>Quota state after applying an adjustment.</summary>
public sealed record SubscriptionQuotaDto(
    int ExtraDays,
    int ExtraEvents,
    int ExtraParticipants,
    DateTimeOffset EndsAt,
    DateTimeOffset GraceEndsAt);

/// <summary>Write-status probe result: the code gates would throw, or null when allowed.</summary>
/// <param name="BlockCode">Null when allowed; otherwise BotDeactivated / SubscriptionExpired / SubscriptionGracePeriod.</param>
public sealed record BotWriteStatusDto(string? BlockCode);

// ─── Platform owners (Service Ownership Bot access, spec §5.1/§16) ────────────

/// <summary>One platform-owner identity that may use the Service Ownership Bot.</summary>
public sealed record PlatformOwnerDto(
    Guid Id,
    long TelegramUserId,
    string Username,
    string DisplayName,
    bool IsActive);

/// <summary>Create/update payload: create when no row carries the TelegramUserId,
/// otherwise refresh the profile and re-activate. Exactly what the owner bot's
/// "owner admins" menu sends.</summary>
public sealed record UpsertPlatformOwnerRequest(
    long TelegramUserId,
    string Username,
    string DisplayName);

/// <summary>Payload of the activate/deactivate switch. Activating an owner never
/// creates rows; deactivating is refused for the LAST active owner (avoid lock-out).</summary>
public sealed record SetPlatformOwnerRequest(bool IsActive);

/// <summary>Current value of one platform-wide setting (owner-bot settings menu).</summary>
public sealed record PlatformSettingDto(string Value);

/// <summary>Request body of the registrations-after-expiry toggle.</summary>
public sealed record SetPlatformSettingRequest(string Value);

/// <summary>
/// G4 admin-bot "subscription" card (GET /api/limits/subscription): usage/limit
/// pairs for the tenant's current period. Limit null = cap inactive → "unlimited".
/// </summary>
public sealed record TenantSubscriptionDto(
    string? PlanName,
    string? PlanCode,
    /// <summary>"فعال" | "لطف" | "منقضی" | "بدون اشتراک".</summary>
    string Status,
    DateTimeOffset? EndsAt,
    DateTimeOffset? GraceEndsAt,
    long EventsHeldThisPeriod,
    long? MaxEventsThisPeriod,
    long ActiveEvents,
    long? MaxActiveEvents,
    long TotalEvents,
    long? MaxTotalEvents,
    long ParticipantsUsedThisPeriod,
    long? MaxParticipantsThisPeriod);
