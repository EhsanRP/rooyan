using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Contracts.Admin;

/// <summary>Result of the "am I admin?" probe used by the admin bot's security gate.</summary>
/// <param name="IsAdmin">True when the acting Telegram user is an active admin of this tenant.</param>
/// <param name="Role">Resolved role string (Admin / SuperAdmin).</param>
public sealed record AdminMeDto(bool IsAdmin, string Role);

/// <summary>A receipt awaiting admin review (spec §12 PaymentReview audience).</summary>
public sealed record PendingPaymentDto(
    Guid PaymentId,
    Guid RegistrationId,
    Guid EventId,
    string EventName,
    long Amount,
    string PayerName,
    long PayerTelegramUserId,
    DateTimeOffset SubmittedAt,
    int ReceiptFileCount,
    /// <summary>Total attendees on this receipt's registration (main + companions) —
    /// lets the admin judge whether the amount makes sense.</summary>
    int ParticipantCount,
    /// <summary>Full name of the registration's main (group-leader) participant.</summary>
    string MainParticipantName,
    /// <summary>Companion attendees on the registration (the leader is MainParticipantName's job).</summary>
    string[] CompanionNames);

/// <summary>One participant row on an event's list (spec §11.3).</summary>
public sealed record EventParticipantDto(
    Guid RegistrationParticipantId,
    Guid RegistrationId,
    Guid PersonId,
    Guid? BotUserId,
    long? TelegramUserId,
    string FirstName,
    string LastName,
    string PhoneNumber,
    bool IsMain,
    string RegistrationStatus);

/// <summary>Broadcast aggregate status for admin views (spec §11.4).</summary>
public sealed record BroadcastStatusDto(
    Guid Id,
    Domain.Enums.BroadcastType Type,
    Domain.Enums.BroadcastStatus Status,
    int RecipientCount,
    int SuccessCount,
    int FailedCount,
    DateTimeOffset? CompletedAt);

/// <summary>Preview result with resolved recipient count before queueing.</summary>
public sealed record BroadcastPreviewResult(int RecipientCount, string PreviewText);

/// <summary>Admin row for one contact entry (settings menu).</summary>
public sealed record ContactMethodAdminDto(
    Guid Id,
    Domain.Enums.ContactMethodType Type,
    string Value,
    string? DisplayLabel,
    bool IsActive);

/// <summary>Admin row for one promoted channel.</summary>
public sealed record ChannelAdminDto(Guid Id, string Title, string TelegramUrl, bool IsActive);

/// <summary>Admin row for one receiving account.</summary>
public sealed record PaymentMethodAdminDto(
    Guid Id,
    string Title,
    string BankName,
    string CardNumber,
    string? AccountNumber,
    bool IsDefault,
    bool IsActive);

/// <summary>Tenant admin account row for the settings menu (spec §5.2).</summary>
public sealed record TenantAdminDto(
    Guid Id,
    long TelegramUserId,
    string Username,
    Domain.Enums.BotAdminRole Role,
    bool IsActive);

/// <summary>Discount code row for admin views (spec §8.3).</summary>
public sealed record DiscountDto(
    Guid Id,
    string Code,
    Domain.Enums.DiscountScopeType ScopeType,
    Domain.Enums.DiscountApplicabilityType Applicability,
    Guid? EventId,
    string? EventName,
    Domain.Enums.DiscountValueType DiscountType,
    long Value,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ExpiresAt,
    bool IsActive,
    int UsageCount,
    long TotalSavedAmount);
