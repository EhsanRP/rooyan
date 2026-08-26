using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Domain.Rules;

/// <summary>
/// Pure capacity arithmetic for events (spec §8.1).
/// All reservation/concurrency safety is enforced transactionally in the
/// Application layer; these rules decide WHAT is allowed.
/// </summary>
public static class CapacityRules
{
    /// <summary>
    /// Computes how many people are currently occupying an event:
    /// confirmed participants + people held by ACTIVE reservations.
    /// </summary>
    /// <param name="confirmedCount">Confirmed participant count.</param>
    /// <param name="activeReservedCount">People held by active reservations.</param>
    /// <returns>Occupied people count.</returns>
    public static int ComputeOccupied(int confirmedCount, int activeReservedCount)
        => confirmedCount + activeReservedCount;

    /// <summary>
    /// Decides whether a registration requesting <paramref name="requestedCount"/>
    /// people can be accepted right now.
    /// </summary>
    /// <param name="event">Target event.</param>
    /// <param name="confirmedCount">Current confirmed participants.</param>
    /// <param name="activeReservedCount">People held by active reservations.</param>
    /// <param name="requestedCount">People requested by this registration.</param>
    /// <returns>Decision with a machine-readable reason when rejected.</returns>
    public static CapacityDecision CanAccept(
        Event @event,
        int confirmedCount,
        int activeReservedCount,
        int requestedCount)
    {
        // Unlimited events accept everything while Active.
        if (@event.IsUnlimitedCapacity || @event.Capacity is null)
        {
            return CapacityDecision.Accept();
        }

        var remaining = @event.Capacity.Value - ComputeOccupied(confirmedCount, activeReservedCount);

        // Fits normally.
        if (remaining >= requestedCount)
        {
            return CapacityDecision.Accept();
        }

        var policy = @event.RegistrationOverCapacityPolicy;

        // Full or over: only AllowOneTimeOverCapacity may pass, and only once
        // (the OverCapacityClosed flag latches until capacity/occupancy recovers).
        if (policy == RegistrationOverCapacityPolicy.AllowOneTimeOverCapacity && !@event.OverCapacityClosed)
        {
            return CapacityDecision.AcceptOverCapacity();
        }

        return CapacityDecision.Reject(remaining <= 0 ? "EventFull" : "InsufficientRemainingCapacity");
    }

    /// <summary>
    /// Admins cannot reduce capacity below confirmed participants (spec §8.1).
    /// </summary>
    /// <param name="confirmedCount">Currently confirmed participants.</param>
    /// <param name="newCapacity">Requested new capacity value (null = unlimited).</param>
    /// <returns>True when the change is legal.</returns>
    public static bool CanChangeCapacityTo(int confirmedCount, int? newCapacity)
        => newCapacity is null || newCapacity.Value >= confirmedCount;
}

/// <summary>Result of a capacity acceptance check.</summary>
public readonly record struct CapacityDecision
{
    /// <summary>Whether the request may proceed at all.</summary>
    public bool IsAllowed { get; init; }

    /// <summary>True when this acceptance consumes the one-time over-capacity allowance.</summary>
    public bool IsOverCapacityAcceptance { get; init; }

    /// <summary>Machine-readable rejection reason (<c>EventFull</c>, <c>InsufficientRemainingCapacity</c>). Null when accepted.</summary>
    public string? RejectionReason { get; init; }

    /// <summary>Builds a normal accept result.</summary>
    public static CapacityDecision Accept() => new() { IsAllowed = true };

    /// <summary>Builds an over-capacity accept result (caller MUST set OverCapacityClosed afterwards).</summary>
    public static CapacityDecision AcceptOverCapacity() =>
        new() { IsAllowed = true, IsOverCapacityAcceptance = true };

    /// <summary>Builds a rejection with reason.</summary>
    public static CapacityDecision Reject(string reason) => new() { IsAllowed = false, RejectionReason = reason };
}
