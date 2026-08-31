using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Contracts.Events;

/// <summary>Brief event card used in lists and menus.</summary>
public sealed record EventSummaryDto(
    Guid Id,
    Guid BotInstanceId,
    string Name,
    string DateText,
    string TimeText,
    string LocationText,
    long PriceRial,
    EventStatus Status,
    bool IsUnlimitedCapacity,
    int? Capacity,
    int OccupiedCount,
    bool IsRegistrationOpen,
    string? UnavailableReason,
    string DeepLinkToken);

/// <summary>Created-event identifiers returned by the create endpoint.</summary>
public sealed record CreateEventResult(Guid EventId, string DeepLinkToken);

/// <summary>One rendered guide section on the event screen (spec §5.3/§10).</summary>
public sealed record GuideSectionViewDto(Guid Id, string Title, string ContentText);

/// <summary>Full event view including description/guide info for the detail screen.</summary>
public sealed record EventDetailDto(
    Guid Id,
    string Name,
    string DescriptionText,
    string? DescriptionEntitiesJson,
    string DateText,
    string TimeText,
    string LocationText,
    double? LocationLatitude,
    double? LocationLongitude,
    string? PosterAdminFileId,
    string? PosterClientFileId,
    long PriceRial,
    bool IsUnlimitedCapacity,
    int? Capacity,
    int OccupiedCount,
    int ConfirmedCount,
    bool IsRegistrationOpen,
    string? UnavailableReason,
    int GuideVersion,
    EventStatus Status,
    string DeepLinkToken,
    IReadOnlyList<GuideSectionViewDto> Guides);

/// <summary>Create/update payload sent by admin bots.</summary>
public sealed record UpsertEventRequest(
    string Name,
    string DescriptionText,
    string? DescriptionEntitiesJson,
    int? Capacity,
    bool IsUnlimitedCapacity,
    long PriceRial,
    string DateText,
    string TimeText,
    DateTimeOffset? StartsAtUtc,
    string LocationText,
    double? LocationLatitude,
    double? LocationLongitude,
    string? PosterAdminFileId,
    string? PosterClientFileId,
    RegistrationOverCapacityPolicy OverCapacityPolicy);

/// <summary>One guide section in create/update payloads.</summary>
public sealed record GuideSectionDto(
    string Title,
    string ContentText,
    string? ContentEntitiesJson,
    int SortOrder);



/// <summary>Event the user attended — price/capacity intentionally excluded (owner requirement).</summary>
public sealed record MyEventDto(
    Guid EventId,
    Guid RegistrationId,
    string Name,
    string DateText,
    string TimeText,
    string LocationText,
    RooyanEventHandler.Domain.Enums.EventStatus Status);

/// <summary>Response for uploading photo for client bot.</summary>
public sealed record UploadPhotoForClientBotResponse(string FileId);
