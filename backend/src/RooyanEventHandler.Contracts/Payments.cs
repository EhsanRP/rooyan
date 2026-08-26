using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Contracts.Payments;

/// <summary>A receiving account shown to the user in the payment step.</summary>
public sealed record PaymentMethodDto(
    Guid Id,
    string Title,
    string BankName,
    string CardNumber,
    string? AccountNumber,
    bool IsDefault);

/// <summary>Invoice view delivered to the user with payment methods.</summary>
public sealed record InvoiceDto(
    Guid InvoiceId,
    Guid RegistrationId,
    long FinalAmount,
    string? DiscountCodeSnapshot,
    DateTimeOffset ExpiresAt,
    InvoiceStatus Status,
    IReadOnlyList<PaymentMethodDto> Methods);
