using Microsoft.EntityFrameworkCore;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Platform;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;
using NotFoundEx = RooyanEventHandler.Application.Common.NotFoundException;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Owner-bot quota adjustments (افزایش/کاهش اشتراک). Decreases may only shave
/// previously added extras (clamp ≥ 0); days physically shift EndsAt/GraceEndsAt.
/// </summary>
public sealed class SubscriptionQuotaTests : IDisposable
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

    public SubscriptionQuotaTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        var bot = new BotInstance
        {
            Id = _adminBotId,
            Name = "QuotaAdmin",
            BotUsername = "quota_admin_bot",
            TelegramBotId = "quota_admin_bot",
            BotTokenEncrypted = "enc",
            Status = BotInstanceStatus.Active
        };
        _db.BotInstances.Add(bot);
        _db.SaveChanges();
    }

    private Subscription SeedActiveSubscription(int extraDays = 0, int extraEvents = 0, int extraParticipants = 0)
    {
        var plan = new Plan
        {
            Code = "QP_" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
            Name = "QuotaPlan",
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
            Status = SubscriptionStatus.Active,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-1),
            EndsAt = DateTimeOffset.UtcNow.AddDays(29),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(32),
            ExtraDays = extraDays,
            ExtraEvents = extraEvents,
            ExtraParticipants = extraParticipants
        });
        _db.SaveChanges();
        return _db.Subscriptions.Single(s => s.BotInstanceId == _adminBotId);
    }

    [Fact]
    public async Task Adjust_DaysDelta_ShiftsWindow_Physically()
    {
        var sub = SeedActiveSubscription();
        var oldEnds = sub.EndsAt;

        var handler = new AdjustSubscriptionQuotaHandler(_db, PlatformContext(), Clock());
        var result = await handler.Handle(
            new AdjustSubscriptionQuotaCommand(_adminBotId, DaysDelta: 10, EventsDelta: 0, ParticipantsDelta: 0),
            CancellationToken.None);

        _db.ChangeTracker.Clear();
        var fresh = await _db.Subscriptions.AsNoTracking().SingleAsync(s => s.Id == sub.Id);

        Assert.Equal(10, result.ExtraDays);
        Assert.Equal(10, fresh.ExtraDays);
        // AddDays uses double math; allow tick-level drift of a couple of seconds.
        Assert.True((fresh.EndsAt - oldEnds.AddDays(10)).Duration() <= TimeSpan.FromSeconds(2), "EndsAt shifted by +10d");
        Assert.True((fresh.GraceEndsAt - oldEnds.AddDays(13)).Duration() <= TimeSpan.FromSeconds(2), "GraceEndsAt shifted by +10d");
    }

    [Fact]
    public async Task Adjust_EventsAndParticipants_Accumulate()
    {
        SeedActiveSubscription(extraEvents: 2, extraParticipants: 10);

        var handler = new AdjustSubscriptionQuotaHandler(_db, PlatformContext(), Clock());
        await handler.Handle(
            new AdjustSubscriptionQuotaCommand(_adminBotId, 0, 3, 40), CancellationToken.None);
        var result = await handler.Handle(
            new AdjustSubscriptionQuotaCommand(_adminBotId, 0, 1, 5), CancellationToken.None);

        Assert.Equal(2 + 3 + 1, result.ExtraEvents);
        Assert.Equal(10 + 40 + 5, result.ExtraParticipants);
    }

    [Fact]
    public async Task Adjust_Decrease_NeverBelowZero()
    {
        SeedActiveSubscription(extraEvents: 5, extraParticipants: 10);

        var handler = new AdjustSubscriptionQuotaHandler(_db, PlatformContext(), Clock());
        // Decrease by more than available → clamps at zero, never negative.
        var result = await handler.Handle(
            new AdjustSubscriptionQuotaCommand(_adminBotId, DaysDelta: 0, EventsDelta: -100, ParticipantsDelta: -1),
            CancellationToken.None);

        Assert.Equal(0, result.ExtraEvents);
        Assert.Equal(9, result.ExtraParticipants);
        Assert.Equal(0, result.ExtraDays);
    }

    [Fact]
    public async Task Adjust_NoActiveSubscription_Throws()
    {
        // No subscription seeded at all.
        var handler = new AdjustSubscriptionQuotaHandler(_db, PlatformContext(), Clock());

        await Assert.ThrowsAsync<NotFoundEx>(() => handler.Handle(
            new AdjustSubscriptionQuotaCommand(_adminBotId, 1, 0, 0), CancellationToken.None));
    }

    public void Dispose() => _db.Dispose();
}
