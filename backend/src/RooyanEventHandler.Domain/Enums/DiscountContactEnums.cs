namespace RooyanEventHandler.Domain.Enums;

/// <summary>Who may use a discount code (spec §8.3).</summary>
public enum DiscountScopeType
{
    /// <summary>Anyone in this bot can use the code.</summary>
    Public = 0,

    /// <summary>Restricted to a single BotUser.</summary>
    Private = 1
}

/// <summary>Which events a discount applies to (spec §8.3).</summary>
public enum DiscountApplicabilityType
{
    /// <summary>Valid for every event of this bot.</summary>
    AllEvents = 0,

    /// <summary>Valid only for <c>Discount.EventId</c>.</summary>
    SpecificEvent = 1
}

/// <summary>How the discount value is interpreted.</summary>
public enum DiscountValueType
{
    /// <summary><c>Value</c> is a whole percentage (1–100).</summary>
    Percentage = 0,

    /// <summary><c>Value</c> is a fixed amount in Rial.</summary>
    FixedAmount = 1
}

/// <summary>Kinds of contact methods shown to end users (spec §5.2).</summary>
public enum ContactMethodType
{
    /// <summary>Support Telegram handle/link.</summary>
    Telegram = 0,

    /// <summary>Instagram profile.</summary>
    Instagram = 1,

    /// <summary>Phone number.</summary>
    Phone = 2,

    /// <summary>WhatsApp number.</summary>
    WhatsApp = 3,

    /// <summary>E-mail address.</summary>
    Email = 4,

    /// <summary>Website URL.</summary>
    Website = 5,

    /// <summary>Anything else.</summary>
    Other = 6
}

/// <summary>Roles inside a bot instance's admin table (spec §3, §5.2).</summary>
public enum BotAdminRole
{
    /// <summary>Standard administrator: events, participants, payments, discounts, broadcasts.</summary>
    Admin = 0,

    /// <summary>
    /// The single full-access admin per BotInstance (the customer owner).
    /// Cannot be deleted or deactivated (spec §3).
    /// </summary>
    SuperAdmin = 1
}
