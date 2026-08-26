namespace RooyanEventHandler.Domain.DomainEvents;

/// <summary>
/// Marker for lightweight domain events raised by Application handlers after a
/// state change. Events are translated into queued <c>Notification</c> rows by
/// the handler itself — there is no in-process auto-dispatch, keeping flow
/// explicit and testable (documented design decision).
/// </summary>
public interface IDomainEvent
{
    /// <summary>Tenant the event belongs to.</summary>
    Guid BotInstanceId { get; }

    /// <summary>UTC moment the event occurred.</summary>
    DateTimeOffset OccurredAtUtc { get; }
}
