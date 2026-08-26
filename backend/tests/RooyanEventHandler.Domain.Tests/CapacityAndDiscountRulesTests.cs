using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Domain.Rules;
using Xunit;

namespace RooyanEventHandler.Domain.Tests;

/// <summary>Critical capacity rules (spec §8.1) — the heart of the reservation model.</summary>
public sealed class CapacityRulesTests
{
    private static Event LimitedEvent(int capacity, RegistrationOverCapacityPolicy policy) => new()
    {
        Capacity = capacity,
        IsUnlimitedCapacity = false,
        RegistrationOverCapacityPolicy = policy
    };

    [Fact]
    public void Accepts_WhenRemainingCoversRequest()
    {
        var decision = CapacityRules.CanAccept(LimitedEvent(10, RegistrationOverCapacityPolicy.RejectOverCapacity), 6, 2, 2);
        Assert.True(decision.IsAllowed);
        Assert.False(decision.IsOverCapacityAcceptance);
    }

    [Fact]
    public void Rejects_WhenFull_PolicyDisabled()
    {
        var decision = CapacityRules.CanAccept(LimitedEvent(10, RegistrationOverCapacityPolicy.RejectOverCapacity), 8, 2, 1);
        Assert.False(decision.IsAllowed);
        Assert.Equal("EventFull", decision.RejectionReason);
    }

    [Fact]
    public void AllowOneTimeOverCapacity_AcceptsOnce_ThenLatchesClosed()
    {
        var @event = LimitedEvent(10, RegistrationOverCapacityPolicy.AllowOneTimeOverCapacity);

        // Remaining = 0 but policy allows ONE over-capacity acceptance.
        var decision = CapacityRules.CanAccept(@event, confirmedCount: 10, activeReservedCount: 0, requestedCount: 3);
        Assert.True(decision.IsAllowed);
        Assert.True(decision.IsOverCapacityAcceptance);

        // Latch closes the event afterwards.
        @event.OverCapacityClosed = true;
        var second = CapacityRules.CanAccept(@event, 13, 0, 1);
        Assert.False(second.IsAllowed);
    }

    [Theory]
    [InlineData(5, 5, true)]
    [InlineData(5, 4, false)]
    public void CapacityCannotDropBelowConfirmed(int confirmed, int newCapacity, bool expected)
    {
        Assert.Equal(expected, CapacityRules.CanChangeCapacityTo(confirmed, newCapacity));
    }

    [Fact]
    public void UnlimitedEvents_AcceptAnything()
    {
        var unlimited = new Event { IsUnlimitedCapacity = true, Capacity = null };
        Assert.True(CapacityRules.CanAccept(unlimited, 999, 999, 100).IsAllowed);
    }
}

/// <summary>Discount arithmetic and validity (spec §8.3).</summary>
public sealed class DiscountRulesTests
{
    [Fact]
    public void Percentage_Discount_CapsAtBase()
    {
        var discount = new Discount { DiscountType = DiscountValueType.Percentage, Value = 50 };
        Assert.Equal(500, DiscountRules.ComputeAmount(discount, baseAmountRial: 1000));
    }

    [Fact]
    public void Fixed_Discount_CannotExceedBase()
    {
        var discount = new Discount { DiscountType = DiscountValueType.FixedAmount, Value = 1500 };
        Assert.Equal(1000, DiscountRules.ComputeAmount(discount, baseAmountRial: 1000));
    }

    [Fact]
    public void Private_Discount_Rejected_ForOtherUsers()
    {
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var discount = new Discount { ScopeType = DiscountScopeType.Private, UserId = owner };

        Assert.NotNull(DiscountRules.Validate(discount, DateTimeOffset.UtcNow, botUserId: other, eventId: Guid.NewGuid()));
        Assert.Null(DiscountRules.Validate(discount, DateTimeOffset.UtcNow, botUserId: owner, eventId: Guid.NewGuid()));
    }

    [Fact]
    public void Expired_Code_Rejected_AtApplicationTime()
    {
        var discount = new Discount { IsActive = true, ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1) };
        Assert.Equal("DiscountExpired", DiscountRules.Validate(
            discount, DateTimeOffset.UtcNow, Guid.NewGuid(), Guid.NewGuid()));
    }
}
