using Microsoft.EntityFrameworkCore;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Payments;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Limits;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Expiry gate on receipt review (owner decision): after the plan expires the
/// customer must NO LONGER approve/reject payment receipts, while participants
/// of ongoing events keep registering (covered in ExtrasAndGatesTests).
/// </summary>
public sealed class PaymentReviewGateTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _adminBotId = Guid.NewGuid();

    /// <summary>Cap notifications are out of scope for these tests (stubbed).</summary>
    private static readonly ICapReachedNotifier NoCaps = Substitute.For<ICapReachedNotifier>();

    public PaymentReviewGateTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);
    }

    private ICurrentContext AdminContext()
    {
        var ctx = Substitute.For<ICurrentContext>();
        ctx.BotInstanceId.Returns(_adminBotId);
        ctx.ActorType.Returns(ActorType.BotAdmin);
        ctx.ActorId.Returns(Guid.NewGuid().ToString());
        return ctx;
    }

    [Fact]
    public async Task ApprovePayment_AfterSubscriptionExpired_ThrowsSubscriptionExpired()
    {
        _db.BotInstances.Add(new BotInstance
        {
            Id = _adminBotId,
            Name = "ExpiredAdmin",
            BotUsername = "expired_admin",
            TelegramBotId = "expired_admin",
            BotTokenEncrypted = "enc",
            Status = BotInstanceStatus.Active
        });

        var plan = new Plan
        {
            Code = "EXP_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            Name = "Old",
            Type = PlanType.Paid,
            BillingPeriodDays = 30,
            IsActive = true
        };
        _db.Plans.Add(plan);
        _db.Subscriptions.Add(new Subscription
        {
            BotInstanceId = _adminBotId,
            PlanId = plan.Id,
            Plan = plan,
            Status = SubscriptionStatus.Expired,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-60),
            EndsAt = DateTimeOffset.UtcNow.AddDays(-30),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(-27)
        });
        await _db.SaveChangesAsync();

        // Enforcement ON (deployment-day state): the gate fires BEFORE any
        // payment lookup — no receipt rows needed to prove the block.
        var features = new FeatureLimitService(_db, new PlanEnforcementOptions { EnforcementEnabled = true });
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(DateTimeOffset.UtcNow);
        var handler = new PaymentReviewHandlers(_db, AdminContext(), clock, features, NoCaps);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => handler.Handle(
            new ApprovePaymentCommand { PaymentId = Guid.NewGuid() }, CancellationToken.None));

        Assert.Equal("SubscriptionExpired", ex.Code);
    }

    public void Dispose() => _db.Dispose();
}
