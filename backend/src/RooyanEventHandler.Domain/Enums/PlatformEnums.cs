namespace RooyanEventHandler.Domain.Enums;

/// <summary>Activation state of a customer bot instance (spec §14).</summary>
public enum BotInstanceStatus
{
    /// <summary>Serving users normally.</summary>
    Active = 0,

    /// <summary>Deactivated by the platform owner; bot stops responding.</summary>
    Deactivated = 1
}

/// <summary>
/// Kind of plan. Owner decision: Trial and Free are real, fully platform-managed
/// plans — not a separate trial mechanism (supersedes spec §5.1 BotTrial/TrialPolicy).
/// </summary>
public enum PlanType
{
    /// <summary>No-cost plan with its own feature limits.</summary>
    Free = 0,

    /// <summary>Time-limited plan; duration comes from BillingPeriodDays.</summary>
    Trial = 1,

    /// <summary>Paid subscription plan.</summary>
    Paid = 2
}

/// <summary>Subscription lifecycle (spec §18).</summary>
public enum SubscriptionStatus
{
    /// <summary>All plan capabilities available.</summary>
    Active = 0,

    /// <summary>End date passed; data readable but new events blocked.</summary>
    GracePeriod = 1,

    /// <summary>Grace ended; bot service disabled per platform policy; data retained.</summary>
    Expired = 2,

    /// <summary>Manually disabled by the platform owner.</summary>
    Disabled = 3
}

/// <summary>Whether an edit request on a registration is awaiting review (spec §9.2).</summary>
public enum RegistrationEditRequestStatus
{
    /// <summary>Waiting for admin review.</summary>
    Pending = 0,

    /// <summary>Approved and applied.</summary>
    Approved = 1,

    /// <summary>Rejected; reason stored and delivered to requester.</summary>
    Rejected = 2
}

/// <summary>Who performed an audited action (spec §5.8).</summary>
public enum ActorType
{
    /// <summary>The service-owner platform identity.</summary>
    PlatformOwner = 0,

    /// <summary>Platform web admin account.</summary>
    PlatformAdminUser = 1,

    /// <summary>A customer-bot administrator.</summary>
    BotAdmin = 2,

    /// <summary>An end user of a customer bot.</summary>
    BotUser = 3,

    /// <summary>Background workers / system processes.</summary>
    System = 4
}

/// <summary>Outcome recorded in the append-only audit log (spec §22).</summary>
public enum AuditStatus
{
    /// <summary>State change succeeded.</summary>
    Success = 0,

    /// <summary>Attempted change failed; reason captured.</summary>
    Failure = 1
}
