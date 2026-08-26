namespace RooyanEventHandler.Application.Common;

/// <summary>
/// Stable plan feature keys (spec §17). Values live in <c>PlanFeature</c> rows;
/// these constants are the contract between code and configuration.
/// </summary>
public static class FeatureKeys
{
    /// <summary>Total events ever created by the bot.</summary>
    public const string MaxTotalEvents = "MaxTotalEvents";

    /// <summary>Concurrently active events.</summary>
    public const string MaxActiveEvents = "MaxActiveEvents";

    /// <summary>Maximum people on one event.</summary>
    public const string MaxParticipantsPerEvent = "MaxParticipantsPerEvent";

    /// <summary>Distinct attendees across the bot.</summary>
    public const string MaxTotalParticipants = "MaxTotalParticipants";

    /// <summary>Admins per bot.</summary>
    public const string MaxAdmins = "MaxAdmins";

    /// <summary>Permission: broadcast to all users.</summary>
    public const string CanBroadcastAllUsers = "CanBroadcastAllUsers";

    /// <summary>Cap on recipients of an all-users broadcast.</summary>
    public const string MaxBroadcastRecipients = "MaxBroadcastRecipients";

    /// <summary>Permission: broadcast to one event's participants.</summary>
    public const string CanBroadcastEventParticipants = "CanBroadcastEventParticipants";

    /// <summary>Cap on recipients of an event broadcast.</summary>
    public const string MaxEventBroadcastRecipients = "MaxEventBroadcastRecipients";

    /// <summary>People allowed on a single registration.</summary>
    public const string MaxParticipantsPerRegistration = "MaxParticipantsPerRegistration";

    /// <summary>Receiving accounts per bot.</summary>
    public const string MaxPaymentMethods = "MaxPaymentMethods";

    /// <summary>Active discount codes cap.</summary>
    public const string MaxActiveDiscounts = "MaxActiveDiscounts";

    // ---- Full catalog below completes spec §17; enforcement hooks exist for a
    // ---- growing subset, the rest is configuration surface reserved for future use.

    /// <summary>Private discount codes cap.</summary>
    public const string MaxPrivateDiscounts = "MaxPrivateDiscounts";

    /// <summary>Public discount codes cap.</summary>
    public const string MaxPublicDiscounts = "MaxPublicDiscounts";

    /// <summary>Total distinct attendees cap.</summary>

    /// <summary>Receipt storage quota (bytes).</summary>
    public const string MaxReceiptStorage = "MaxReceiptStorage";

    /// <summary>Total storage quota (bytes).</summary>
    public const string MaxStorage = "MaxStorage";

    /// <summary>Permission: attach guide sections to events.</summary>
    public const string CanUseEventGuides = "CanUseEventGuides";

    /// <summary>Permission: attach map location to events.</summary>
    public const string CanUseEventLocation = "CanUseEventLocation";

    /// <summary>Permission: broadcast to one event's participants.</summary>
    public const string CanUseEventBroadcast = "CanUseEventBroadcast";

    /// <summary>Permission: register on behalf of other people.</summary>
    public const string CanRegisterForOthers = "CanRegisterForOthers";

    /// <summary>Permission: advanced statistics module.</summary>
    public const string CanUseAdvancedStatistics = "CanUseAdvancedStatistics";

    /// <summary>Permission: custom notification templates.</summary>
    public const string CanUseCustomNotificationTemplates = "CanUseCustomNotificationTemplates";

    /// <summary>Events allowed during a trial window.</summary>
    public const string TrialEventLimit = "TrialEventLimit";

    /// <summary>Trial window length in days.</summary>
    public const string TrialDurationDays = "TrialDurationDays";

    /// <summary>
    /// The canonical ordered key set shared by EVERY plan (owner decision:
    /// identical limitation catalog on all plans, differing only by values,
    /// everything disabled until activated).
    /// </summary>
    public static readonly string[] Catalog =
    [
        MaxTotalEvents,
        MaxActiveEvents,
        MaxParticipantsPerEvent,
        MaxTotalParticipants,
        MaxAdmins,
        MaxParticipantsPerRegistration,
        MaxPaymentMethods,
        MaxActiveDiscounts,
        MaxPrivateDiscounts,
        MaxPublicDiscounts,
        CanBroadcastAllUsers,
        MaxBroadcastRecipients,
        CanBroadcastEventParticipants,
        MaxEventBroadcastRecipients,
        CanUseEventGuides,
        CanUseEventLocation,
        CanUseEventBroadcast,
        CanRegisterForOthers,
        CanUseAdvancedStatistics,
        CanUseCustomNotificationTemplates,
        MaxStorage,
        MaxReceiptStorage,
        TrialEventLimit,
        TrialDurationDays
    ];
}
