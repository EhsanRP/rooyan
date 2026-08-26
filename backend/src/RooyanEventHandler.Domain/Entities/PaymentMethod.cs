using RooyanEventHandler.Domain.Common;

namespace RooyanEventHandler.Domain.Entities;

/// <summary>
/// The event owner's own receiving account shown to end users for payment
/// (spec §5.5). This is RECEIVING-side data only — never end-user payment info.
/// </summary>
/// <remarks>At most one ACTIVE default per bot (filtered unique index).</remarks>
public class PaymentMethod : BaseEntity, ITenantScoped
{
    /// <inheritdoc />
    public Guid BotInstanceId { get; set; }

    /// <summary>Display title, e.g. "Mellat — personal card".</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Bank name.</summary>
    public string BankName { get; set; } = string.Empty;

    /// <summary>Card number digits (display-formatted at render time).</summary>
    public string CardNumber { get; set; } = string.Empty;

    /// <summary>Optional IBAN/account number alternative.</summary>
    public string? AccountNumber { get; set; }

    /// <summary>Default method pre-selected in the payment step. Only one active default per bot.</summary>
    public bool IsDefault { get; set; }

    /// <summary>Inactive methods are hidden from users.</summary>
    public bool IsActive { get; set; } = true;
}
