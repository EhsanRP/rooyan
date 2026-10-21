namespace RooyanEventHandler.Domain.Enums;

/// <summary>Audience of a broadcast (spec §11.4–11.5).</summary>
public enum BroadcastType
{
    /// <summary>Sent to every non-blocked user of the bot.</summary>
    AllUsers = 0,

    /// <summary>Sent to participants of one specific event.</summary>
    EventParticipants = 1
}

/// <summary>Aggregate delivery status of a broadcast job.</summary>
public enum BroadcastStatus
{
    /// <summary>Recipients snapshotted; waiting for the worker.</summary>
    Queued = 0,

    /// <summary>Worker is actively delivering.</summary>
    Running = 1,

    /// <summary>All recipients attempted.</summary>
    Completed = 2,

    /// <summary>Cancelled before completion by an admin.</summary>
    Cancelled = 3
}

/// <summary>Per-recipient delivery state used for resumable broadcast delivery (spec §21).</summary>
public enum BroadcastRecipientStatus
{
    /// <summary>Not yet attempted.</summary>
    Pending = 0,

    /// <summary>Delivered successfully.</summary>
    Sent = 1,

    /// <summary>Attempt(s) failed permanently after retries; <c>LastError</c> holds why.</summary>
    Failed = 2
}

/// <summary>Delivery status of a queued system notification.</summary>
public enum NotificationStatus
{
    /// <summary>Waiting for <c>ScheduledAt</c>; worker will pick it up.</summary>
    Scheduled = 0,

    /// <summary>Delivered to Telegram.</summary>
    Sent = 1,

    /// <summary>Permanent failure after retries.</summary>
    Failed = 2,

    /// <summary>Cancelled before delivery (e.g. event re-updated).</summary>
    Cancelled = 3
}

/// <summary>Who a notification row targets; interpretation depends on the key (spec §12).</summary>
public enum RecipientScopeType
{
    /// <summary><c>RecipientId</c> = BotUser id.</summary>
    User = 0,

    /// <summary>All active admins of the tenant.</summary>
    AllAdmins = 1,

    /// <summary><c>RecipientId</c> = Event id; deliver to its confirmed participants.</summary>
    EventConfirmedParticipants = 2,

    /// <summary><c>RecipientId</c> = Event id; deliver to eligible (non-blocked) users.</summary>
    EligibleUsers = 3,

    /// <summary>All ACTIVE platform owners (G5): each receives one message abstract
    /// the notification's tenant admin-bot token; RecipientId stays null.</summary>
    PlatformOwners = 4
}
