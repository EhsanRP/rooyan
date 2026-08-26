using RooyanEventHandler.Domain.DomainEvents;

namespace RooyanEventHandler.Domain.DomainEvents;

/// <summary>Raised when capacity becomes available again after a full state — triggers EventCapacityIncreased notifications (spec §8.1).</summary>
public sealed record EventCapacityReopened(Guid BotInstanceId, Guid EventId, DateTimeOffset OccurredAtUtc) : IDomainEvent;

/// <summary>Raised when a payment approval confirms participants — triggers RegistrationConfirmed notification.</summary>
public sealed record RegistrationConfirmed(Guid BotInstanceId, Guid RegistrationId, Guid InvoiceId, DateTimeOffset OccurredAtUtc) : IDomainEvent;

/// <summary>Raised when an admin cancels an event — triggers EventCancelled to confirmed participants.</summary>
public sealed record EventCancelled(Guid BotInstanceId, Guid EventId, DateTimeOffset OccurredAtUtc) : IDomainEvent;

/// <summary>Raised on important event-field changes — triggers EventUpdated to confirmed participants.</summary>
public sealed record EventUpdated(Guid BotInstanceId, Guid EventId, DateTimeOffset OccurredAtUtc) : IDomainEvent;
