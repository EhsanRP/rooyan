using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Contracts.Registrations;

/// <summary>One attendee line collected during the registration flow.</summary>
public sealed record ParticipantInputDto(
    string FirstName,
    string LastName,
    string PhoneNumber);

/// <summary>Starts/advances the registration flow. Sent by the client bot per flow step.</summary>
public sealed record StartRegistrationRequest(
    Guid EventId,
    Guid BotUserId,
    long TelegramUserId,
    ParticipantInputDto MainParticipant,
    IReadOnlyList<ParticipantInputDto> Companions);

/// <summary>Registration state as seen by the user after each step.</summary>
public sealed record RegistrationStatusDto(
    Guid RegistrationId,
    RegistrationStatus Status,
    Guid EventId,
    int ParticipantCount,
    long OriginalAmount,
    long DiscountAmount,
    long FinalAmount,
    Guid? InvoiceId,
    DateTimeOffset? InvoiceExpiresAt);

/// <summary>One attendee of ONE registration, main (leader) first — used by the
/// client bot's "my events" companion list.</summary>
public sealed record RegistrationParticipantDto(
    string FirstName,
    string LastName,
    bool IsMain);

/// <summary>User applies an optional discount at the DiscountOptional step.</summary>
public sealed record ApplyDiscountRequest(string Code);

/// <summary>Confirms calculated amounts and creates Invoice + Reservation (capacity reserved).</summary>
public sealed record ConfirmRegistrationRequest(Guid BotUserId);

/// <summary>Created registration id and current amounts (response of the start step).</summary>
public sealed record StartRegistrationResult(
    Guid RegistrationId,
    int ParticipantCount,
    long OriginalAmount);

/// <summary>New amounts after a discount application.</summary>
public sealed record ApplyDiscountResult(long DiscountAmount, long FinalAmount);

/// <summary>Created invoice details shown with payment methods.</summary>
public sealed record InvoiceCreatedResult(
    Guid InvoiceId,
    long FinalAmount,
    DateTimeOffset ExpiresAt);
