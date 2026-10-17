using Microsoft.EntityFrameworkCore;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Platform;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Renewal coverage (owner-bot "تمدید" flow ends at CreateSubscription):
/// the old row closes, the new row carries the SELECTED plan's full window,
/// the bot reactivates, and owner-managed extras reset to zero.
/// </summary>
public sealed class RenewalLifecycleTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _adminBotId = Guid.NewGuid();

    private ICurrentContext PlatformContext()
    {
        var ctx = Substitute.For<ICurrentContext>();
        ctx.IsPlatformScope.Returns(true);
        ctx.ActorType.Returns(ActorType.PlatformOwner);
        ctx.ActorId.Returns(Guid.NewGuid().ToString());
        return ctx;
    }

    private IDateTime Clock()
    {
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(DateTimeOffset.UtcNow);
        return clock;
    }

    public RenewalLifecycleTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        _db.BotInstances.Add(new BotInstance
        {
            Id = _adminBotId,
            Name = "TestAdmin",
            BotUsername = "test_admin_bot",
            TelegramBotId = "test_admin_bot",
            BotTokenEncrypted = "enc",
            Status = BotInstanceStatus.Active
        });
        _db.SaveChanges();
    }

    private Plan SeedPlan(string code, PlanType type, int days, long price)
    {
        var plan = new Plan
        {
            Code = code,
            Name = code,
            Type = type,
            BillingPeriodDays = days,
            PriceRial = price,
            IsActive = true
        };
        foreach (var key in FeatureKeys.Catalog)
        {
            plan.Features.Add(new PlanFeature
            {
                PlanId = plan.Id,
                FeatureKey = key,
                IsEnabled = false,
                LimitValue = null
            });
        }
        _db.Plans.Add(plan);
        _db.SaveChanges();
        return plan;
    }

    [Fact]
    public async Task Renewal_ClosesCurrent_CreatesNewActiveRow_WithPlanWindow()
    {
        var oldPlan = SeedPlan("OLD" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(), PlanType.Paid, 30, 1);
        var newPlan = SeedPlan("BASIC" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(), PlanType.Paid, 30, 3_500_000);

        var original = new Subscription
        {
            BotInstanceId = _adminBotId,
            PlanId = oldPlan.Id,
            Plan = oldPlan,
            Status = SubscriptionStatus.Active,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-30),
            EndsAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(2),
            ExtraDays = 10,
            ExtraEvents = 7,
            ExtraParticipants = 55
        };
        _db.Subscriptions.Add(original);
        await _db.SaveChangesAsync();

        var handler = new CreateSubscriptionHandler(_db, PlatformContext(), Clock());
        var result = await handler.Handle(new CreateSubscriptionCommand
        {
            BotInstanceId = _adminBotId,
            PlanCode = newPlan.Code
        }, CancellationToken.None);

        _db.ChangeTracker.Clear();
        var closed = await _db.Subscriptions.AsNoTracking().SingleAsync(s => s.Id == original.Id);
        var fresh = await _db.Subscriptions.AsNoTracking().SingleAsync(s => s.Id == result.Id);

        Assert.Equal(SubscriptionStatus.Expired, closed.Status);
        Assert.Equal(SubscriptionStatus.Active, fresh.Status);
        Assert.Equal(newPlan.Id, fresh.PlanId);

        // Paid plan: EndsAt = start + 30d, grace +3d.
        Assert.True((fresh.EndsAt - fresh.StartsAt.AddDays(30)).Duration() <= TimeSpan.FromSeconds(2));
        Assert.True((fresh.GraceEndsAt - fresh.StartsAt.AddDays(33)).Duration() <= TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Renewal_ResetsOwnerExtras_ToZero()
    {
        var oldPlan = SeedPlan("OLD2" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(), PlanType.Paid, 30, 1);
        var newPlan = SeedPlan("PRO" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(), PlanType.Paid, 30, 7_700_000);

        _db.Subscriptions.Add(new Subscription
        {
            BotInstanceId = _adminBotId,
            PlanId = oldPlan.Id,
            Plan = oldPlan,
            Status = SubscriptionStatus.Active,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-30),
            EndsAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(2),
            ExtraDays = 14,
            ExtraEvents = 9,
            ExtraParticipants = 120
        });
        await _db.SaveChangesAsync();

        var handler = new CreateSubscriptionHandler(_db, PlatformContext(), Clock());
        var result = await handler.Handle(new CreateSubscriptionCommand
        {
            BotInstanceId = _adminBotId,
            PlanCode = newPlan.Code
        }, CancellationToken.None);

        _db.ChangeTracker.Clear();
        var fresh = await _db.Subscriptions.AsNoTracking().SingleAsync(s => s.Id == result.Id);

        // New plan = clean start: owner-adjustments do NOT carry over.
        Assert.Equal(0, fresh.ExtraDays);
        Assert.Equal(0, fresh.ExtraEvents);
        Assert.Equal(0, fresh.ExtraParticipants);
    }

    [Fact]
    public async Task Renewal_ReactivatesDeactivatedBot()
    {
        var bot = await _db.BotInstances.AsNoTracking().SingleAsync(b => b.Id == _adminBotId);
        _db.ChangeTracker.Clear();
        var tracked = await _db.BotInstances.SingleAsync(b => b.Id == _adminBotId);
        tracked.Status = BotInstanceStatus.Deactivated;
        await _db.SaveChangesAsync();

        var plan = SeedPlan("TRIAL" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(), PlanType.Trial, 14, 0);

        var handler = new CreateSubscriptionHandler(_db, PlatformContext(), Clock());
        await handler.Handle(new CreateSubscriptionCommand
        {
            BotInstanceId = _adminBotId,
            PlanCode = plan.Code
        }, CancellationToken.None);

        _db.ChangeTracker.Clear();
        var after = await _db.BotInstances.AsNoTracking().SingleAsync(b => b.Id == _adminBotId);

        Assert.Equal(BotInstanceStatus.Active, after.Status);
    }

    public void Dispose() => _db.Dispose();
}
