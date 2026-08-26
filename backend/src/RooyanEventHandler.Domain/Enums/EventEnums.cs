namespace RooyanEventHandler.Domain.Enums;

/// <summary>Status of an event (spec §5.3).</summary>
public enum EventStatus
{
    /// <summary>Event accepts registrations.</summary>
    Active = 0,

    /// <summary>Event has taken place; read-only for users, still visible in lists.</summary>
    Completed = 1,

    /// <summary>Event was cancelled by an admin; confirmed participants are notified.</summary>
    Cancelled = 2
}

/// <summary>
/// What happens when a registration would push an event beyond its capacity (spec §8.1).
/// </summary>
public enum RegistrationOverCapacityPolicy
{
    /// <summary>Registration is unavailable once remaining capacity &lt; requested participants.</summary>
    RejectOverCapacity = 0,

    /// <summary>
    /// A registration larger than remaining capacity may be accepted exactly once;
    /// afterwards the event closes to further registrations until capacity increases
    /// or active reservations expire.
    /// </summary>
    AllowOneTimeOverCapacity = 1
}
