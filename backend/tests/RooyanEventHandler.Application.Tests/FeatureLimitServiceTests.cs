using Microsoft.EntityFrameworkCore;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Events;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Limits;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Dedicated coverage for the plan feature/limit system (spec §17).
/// <see cref="FeatureLimitService"/> is the single enforcement point — every
/// handler delegates to it — so these tests lock its contract:
/// dormant-by-default (disabled = unrestricted), windowed subscription
/// resolution, per-tenant isolation, and the &gt;= boundary.
/// </summary>
public sealed class FeatureLimitServiceTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _botId = Guid.NewGuid();

    /// <summary>Enforcement ON for gate/limit tests (mirrors prod when released).</summary>
    private static PlanEnforcementOptions LimitsOn => new() { EnforcementEnabled = true };

    /// <summary>Enforcement OFF (pre-release default): gates must be strict no-ops.</summary>
    private static PlanEnforcementOptions LimitsOff => new() { EnforcementEnabled = false };

    /// <summary>Cap notifications are out of scope for these tests (stubbed).</summary>
    private static readonly ICapReachedNotifier NoCaps = Substitute.For<ICapReachedNotifier>();

    public FeatureLimitServiceTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);
    }

    // ─── GetAsync resolution ────────────────────────────────────────────

    [Fact]
    public async Task GetAsync_NoSubscription_ReturnsDisabled()
    {
        var svc = new FeatureLimitService(_db, LimitsOn);

        var limit = await svc.GetAsync(_botId, FeatureKeys.MaxActiveEvents);

        Assert.False(limit.IsEnabled);
        Assert.Null(limit.LimitValue);
    }

    [Fact]
    public async Task GetAsync_OtherTenantSubscription_IsIgnored()
    {
        SeedSubscription(Guid.NewGuid(), SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxActiveEvents, true, 3));

        var svc = new FeatureLimitService(_db, LimitsOn);

        var limit = await svc.GetAsync(_botId, FeatureKeys.MaxActiveEvents);

        Assert.False(limit.IsEnabled);
    }

    [Fact]
    public async Task GetAsync_ExpiredStatus_ReturnsDisabled()
    {
        SeedSubscription(_botId, SubscriptionStatus.Expired,
            DateTimeOffset.UtcNow.AddDays(-5), DateTimeOffset.UtcNow.AddDays(5),
            (FeatureKeys.MaxActiveEvents, true, 3));

        var svc = new FeatureLimitService(_db, LimitsOn);

        var limit = await svc.GetAsync(_botId, FeatureKeys.MaxActiveEvents);

        Assert.False(limit.IsEnabled);
    }

    [Fact]
    public async Task GetAsync_FutureSubscription_ReturnsDisabled()
    {
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(1), DateTimeOffset.UtcNow.AddDays(10),
            (FeatureKeys.MaxActiveEvents, true, 3));

        var svc = new FeatureLimitService(_db, LimitsOn);

        var limit = await svc.GetAsync(_botId, FeatureKeys.MaxActiveEvents);

        Assert.False(limit.IsEnabled);
    }

    [Fact]
    public async Task GetAsync_EndedButGraceContinues_StillResolvesFeature()
    {
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-10), DateTimeOffset.UtcNow.AddMinutes(-1),
            (FeatureKeys.MaxActiveEvents, true, 3));

        var svc = new FeatureLimitService(_db, LimitsOn);

        // Grace window (GraceEndsAt) keeps caps enforced; only creation is gated.
        var limit = await svc.GetAsync(_botId, FeatureKeys.MaxActiveEvents);

        Assert.True(limit.IsEnabled);
        Assert.Equal(3, limit.LimitValue);
    }

    [Fact]
    public async Task GetAsync_GraceWindowPassed_ReturnsDisabled()
    {
        var plan = new Plan
        {
            Code = "OLD_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            Name = "Old",
            Type = PlanType.Paid,
            BillingPeriodDays = 30,
            IsActive = true
        };
        plan.Features.Add(new PlanFeature
        {
            PlanId = plan.Id,
            FeatureKey = FeatureKeys.MaxActiveEvents,
            IsEnabled = true,
            LimitValue = 3
        });
        _db.Plans.Add(plan);
        _db.Subscriptions.Add(new Subscription
        {
            BotInstanceId = _botId,
            PlanId = plan.Id,
            Plan = plan,
            Status = SubscriptionStatus.GracePeriod,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-40),
            EndsAt = DateTimeOffset.UtcNow.AddDays(-5),
            GraceEndsAt = DateTimeOffset.UtcNow.AddMinutes(-1)
        });
        await _db.SaveChangesAsync();

        var svc = new FeatureLimitService(_db, LimitsOn);

        var limit = await svc.GetAsync(_botId, FeatureKeys.MaxActiveEvents);

        Assert.False(limit.IsEnabled);
    }

    [Fact]
    public async Task GetAsync_ActiveSubscription_ReturnsEnabledLimit()
    {
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxActiveEvents, true, 7));

        var svc = new FeatureLimitService(_db, LimitsOn);

        var limit = await svc.GetAsync(_botId, FeatureKeys.MaxActiveEvents);

        Assert.True(limit.IsEnabled);
        Assert.Equal(7, limit.LimitValue);
    }

    [Fact]
    public async Task GetAsync_BooleanFeature_ReturnsEnabledWithNullLimit()
    {
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.CanUseEventGuides, true, null));

        var svc = new FeatureLimitService(_db, LimitsOn);

        var limit = await svc.GetAsync(_botId, FeatureKeys.CanUseEventGuides);

        Assert.True(limit.IsEnabled);
        Assert.Null(limit.LimitValue);
    }

    [Fact]
    public async Task GetAsync_MissingFeatureKey_ReturnsDisabled()
    {
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxActiveEvents, true, 5));

        var svc = new FeatureLimitService(_db, LimitsOn);

        var limit = await svc.GetAsync(_botId, FeatureKeys.MaxAdmins);

        Assert.False(limit.IsEnabled);
    }

    [Fact]
    public async Task GetAsync_PicksLatestEndsAt_WhenMultipleActive()
    {
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-5), DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxActiveEvents, true, 2));
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-5), DateTimeOffset.UtcNow.AddDays(9),
            (FeatureKeys.MaxActiveEvents, true, 9));

        var svc = new FeatureLimitService(_db, LimitsOn);

        var limit = await svc.GetAsync(_botId, FeatureKeys.MaxActiveEvents);

        Assert.True(limit.IsEnabled);
        Assert.Equal(9, limit.LimitValue);
    }

    [Fact]
    public async Task PeriodStart_PicksStartsAt_OfLatestEndsAt_WhenMultipleActive()
    {
        var earlyStart = DateTimeOffset.UtcNow.AddDays(-20);
        SeedSubscription(_botId, SubscriptionStatus.Active,
            earlyStart, DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxActiveEvents, true, 2));
        var lateStart = DateTimeOffset.UtcNow.AddDays(-5);
        SeedSubscription(_botId, SubscriptionStatus.Active,
            lateStart, DateTimeOffset.UtcNow.AddDays(9),
            (FeatureKeys.MaxActiveEvents, true, 9));

        var svc = new FeatureLimitService(_db, LimitsOn);

        // Renewal semantics: the newest subscription row defines the period.
        Assert.Equal(lateStart.ToUnixTimeSeconds(),
            (await svc.GetCurrentPeriodStartAsync(_botId))!.Value.ToUnixTimeSeconds());
    }

    // ─── EnsureWithinLimitAsync ─────────────────────────────────────────

    [Fact]
    public async Task Ensure_DisabledFeature_NeverThrows()
    {
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxActiveEvents, false, 1));

        var svc = new FeatureLimitService(_db, LimitsOn);

        // Dormant-by-default: disabled limitation imposes NO restriction,
        // even when usage far exceeds the stored amount.
        await svc.EnsureWithinLimitAsync(_botId, FeatureKeys.MaxActiveEvents, 999);
    }

    [Fact]
    public async Task Ensure_NoSubscription_NeverThrows()
    {
        var svc = new FeatureLimitService(_db, LimitsOn);

        await svc.EnsureWithinLimitAsync(_botId, FeatureKeys.MaxActiveEvents, 999);
    }

    [Fact]
    public async Task Ensure_EnabledWithNullLimit_NeverThrows()
    {
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxActiveEvents, true, null));

        var svc = new FeatureLimitService(_db, LimitsOn);

        await svc.EnsureWithinLimitAsync(_botId, FeatureKeys.MaxActiveEvents, long.MaxValue);
    }

    [Fact]
    public async Task Ensure_UsageBelowMax_Passes()
    {
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxTotalEvents, true, 5));

        var svc = new FeatureLimitService(_db, LimitsOn);

        await svc.EnsureWithinLimitAsync(_botId, FeatureKeys.MaxTotalEvents, 4);
    }

    [Fact]
    public async Task Ensure_UsageAtMax_ThrowsPlanLimitExceeded()
    {
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxTotalEvents, true, 5));

        var svc = new FeatureLimitService(_db, LimitsOn);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svc.EnsureWithinLimitAsync(_botId, FeatureKeys.MaxTotalEvents, 5));

        Assert.Equal("PlanLimitExceeded", ex.Code);
    }

    [Fact]
    public async Task Ensure_UsageAboveMax_ThrowsPlanLimitExceeded()
    {
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxTotalEvents, true, 5));

        var svc = new FeatureLimitService(_db, LimitsOn);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svc.EnsureWithinLimitAsync(_botId, FeatureKeys.MaxTotalEvents, 42));

        Assert.Equal("PlanLimitExceeded", ex.Code);
    }

    // ─── Subscription access / gates ────────────────────────────────

    [Fact]
    public async Task Access_NeverSubscribed_IsActive()
    {
        var svc = new FeatureLimitService(_db, LimitsOn);

        Assert.Equal(SubscriptionAccess.Active,
            await svc.GetSubscriptionAccessAsync(_botId));
        Assert.Null(await svc.GetCurrentPeriodStartAsync(_botId));
    }

    [Fact]
    public async Task Access_ActiveWindow_IsActive()
    {
        var start = DateTimeOffset.UtcNow.AddDays(-1);
        SeedSubscription(_botId, SubscriptionStatus.Active,
            start, DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxActiveEvents, true, 5));

        var svc = new FeatureLimitService(_db, LimitsOn);

        Assert.Equal(SubscriptionAccess.Active,
            await svc.GetSubscriptionAccessAsync(_botId));
        Assert.Equal(start.ToUnixTimeSeconds(),
            (await svc.GetCurrentPeriodStartAsync(_botId))!.Value.ToUnixTimeSeconds());

        await svc.EnsureCanCreateEventAsync(_botId);
        await svc.EnsureBotWritableAsync(_botId);
    }

    [Fact]
    public async Task Access_GraceWindow_BlocksCreationOnly()
    {
        SeedSubscription(_botId, SubscriptionStatus.GracePeriod,
            DateTimeOffset.UtcNow.AddDays(-40), DateTimeOffset.UtcNow.AddDays(-5),
            (FeatureKeys.MaxActiveEvents, true, 5));
        // Push the seeded row into the grace window (EndsAt past, GraceEndsAt future).
        var sub = await _db.Subscriptions.FirstAsync(s => s.BotInstanceId == _botId);
        sub.EndsAt = DateTimeOffset.UtcNow.AddDays(-1);
        sub.GraceEndsAt = DateTimeOffset.UtcNow.AddDays(2);
        await _db.SaveChangesAsync();

        var svc = new FeatureLimitService(_db, LimitsOn);

        Assert.Equal(SubscriptionAccess.GracePeriod,
            await svc.GetSubscriptionAccessAsync(_botId));

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svc.EnsureCanCreateEventAsync(_botId));
        Assert.Equal("SubscriptionGracePeriod", ex.Code);

        // General writes still pass during grace.
        await svc.EnsureBotWritableAsync(_botId);
    }

    [Fact]
    public async Task Access_FullyExpired_BlocksAllWrites()
    {
        SeedSubscription(_botId, SubscriptionStatus.Expired,
            DateTimeOffset.UtcNow.AddDays(-40), DateTimeOffset.UtcNow.AddDays(-30),
            (FeatureKeys.MaxActiveEvents, true, 5));
        var sub = await _db.Subscriptions.FirstAsync(s => s.BotInstanceId == _botId);
        sub.GraceEndsAt = DateTimeOffset.UtcNow.AddDays(-1);
        await _db.SaveChangesAsync();

        // A bot row must exist for the deactivation check path.
        _db.BotInstances.Add(new BotInstance
        {
            Id = _botId, BotUsername = "expired_bot",
            Status = BotInstanceStatus.Active
        });
        await _db.SaveChangesAsync();

        var svc = new FeatureLimitService(_db, LimitsOn);

        Assert.Equal(SubscriptionAccess.ExpiredOrNone,
            await svc.GetSubscriptionAccessAsync(_botId));

        var exCreate = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svc.EnsureCanCreateEventAsync(_botId));
        Assert.Equal("SubscriptionExpired", exCreate.Code);

        var exWrite = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svc.EnsureBotWritableAsync(_botId));
        Assert.Equal("SubscriptionExpired", exWrite.Code);
    }

    [Fact]
    public async Task Access_DeactivatedBot_ThrowsBotDeactivated()
    {
        _db.BotInstances.Add(new BotInstance
        {
            Id = _botId, BotUsername = "off_bot",
            Status = BotInstanceStatus.Deactivated
        });
        await _db.SaveChangesAsync();

        var svc = new FeatureLimitService(_db, LimitsOn);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svc.EnsureBotWritableAsync(_botId));
        Assert.Equal("BotDeactivated", ex.Code);
    }

    // ─── Master switch (pre-release default OFF) ────────────────────

    [Fact]
    public async Task DisabledMasterSwitch_GatesAreNoOps_EvenWhenExpiredAndDeactivated()
    {
        SeedSubscription(_botId, SubscriptionStatus.Expired,
            DateTimeOffset.UtcNow.AddDays(-40), DateTimeOffset.UtcNow.AddDays(-30),
            (FeatureKeys.MaxTotalEvents, true, 1));
        var sub = await _db.Subscriptions.FirstAsync(s => s.BotInstanceId == _botId);
        sub.GraceEndsAt = DateTimeOffset.UtcNow.AddDays(-1);
        _db.BotInstances.Add(new BotInstance
        {
            Id = _botId, BotUsername = "off_bot",
            Status = BotInstanceStatus.Deactivated
        });
        await _db.SaveChangesAsync();

        var svc = new FeatureLimitService(_db, LimitsOff);

        // Exactly the old behavior: nothing throws, probe reports allowed.
        await svc.EnsureCanCreateEventAsync(_botId);
        await svc.EnsureBotWritableAsync(_botId);
        Assert.Null(await svc.GetWriteBlockCodeAsync(_botId, forCreate: true));
        Assert.Null(await svc.GetWriteBlockCodeAsync(_botId, forCreate: false));
    }

    [Fact]
    public async Task Probe_ReturnsCodes_WhenEnabled()
    {
        var svcOn = new FeatureLimitService(_db, LimitsOn);
        Assert.Null(await svcOn.GetWriteBlockCodeAsync(_botId, forCreate: true));

        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxActiveEvents, true, 5));

        // Grace probe.
        var sub = await _db.Subscriptions.FirstAsync(s => s.BotInstanceId == _botId);
        sub.Status = SubscriptionStatus.GracePeriod;
        sub.EndsAt = DateTimeOffset.UtcNow.AddDays(-1);
        sub.GraceEndsAt = DateTimeOffset.UtcNow.AddDays(2);
        await _db.SaveChangesAsync();

        Assert.Equal("SubscriptionGracePeriod",
            await svcOn.GetWriteBlockCodeAsync(_botId, forCreate: true));
        Assert.Null(await svcOn.GetWriteBlockCodeAsync(_botId, forCreate: false));
    }

    // ─── End-to-end enforcement through a real handler ──────────────────

    [Fact]
    public async Task CreateEvent_Blocked_WhenTotalLimitReached()
    {
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxTotalEvents, true, 1),
            (FeatureKeys.MaxActiveEvents, false, null));

        _db.Events.Add(new Domain.Entities.Event
        {
            BotInstanceId = _botId,
            Name = "Existing",
            Status = EventStatus.Active
        });
        await _db.SaveChangesAsync();

        var handler = new CreateEventHandler(_db, AdminContext(), Clock(), new FeatureLimitService(_db, LimitsOn), NoCaps);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            handler.Handle(new CreateEventCommand
            {
                Name = "Second",
                Capacity = 10,
                PriceRial = 100_000,
                DateText = "1405/01/01",
                TimeText = "18:00"
            }, CancellationToken.None));

        Assert.Equal("PlanLimitExceeded", ex.Code);
    }

    [Fact]
    public async Task CreateEvent_Allowed_WhenLimitDormant()
    {
        SeedSubscription(_botId, SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1),
            (FeatureKeys.MaxTotalEvents, false, 1),
            (FeatureKeys.MaxActiveEvents, false, null));

        _db.Events.Add(new Domain.Entities.Event
        {
            BotInstanceId = _botId,
            Name = "Existing",
            Status = EventStatus.Active
        });
        await _db.SaveChangesAsync();

        var handler = new CreateEventHandler(_db, AdminContext(), Clock(), new FeatureLimitService(_db, LimitsOn), NoCaps);

        var result = await handler.Handle(new CreateEventCommand
        {
            Name = "Second",
            Capacity = 10,
            PriceRial = 100_000,
            DateText = "1405/01/01",
            TimeText = "18:00"
        }, CancellationToken.None);

        Assert.NotEqual(Guid.Empty, result.EventId);
    }

    // ─── Helpers ────────────────────────────────────────────────────────

    private void SeedSubscription(
        Guid botId,
        SubscriptionStatus status,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        params (string Key, bool Enabled, long? Limit)[] features)
    {
        var plan = new Plan
        {
            Code = "TEST_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            Name = "Test",
            Type = PlanType.Paid,
            BillingPeriodDays = 30,
            IsActive = true
        };
        foreach (var (key, enabled, limit) in features)
        {
            plan.Features.Add(new PlanFeature
            {
                PlanId = plan.Id,
                FeatureKey = key,
                IsEnabled = enabled,
                LimitValue = limit
            });
        }

        _db.Plans.Add(plan);
        _db.Subscriptions.Add(new Subscription
        {
            BotInstanceId = botId,
            PlanId = plan.Id,
            Plan = plan,
            Status = status,
            StartsAt = startsAt,
            EndsAt = endsAt,
            GraceEndsAt = endsAt.AddDays(3)
        });
        _db.SaveChanges();
    }

    private ICurrentContext AdminContext()
    {
        var ctx = Substitute.For<ICurrentContext>();
        ctx.BotInstanceId.Returns(_botId);
        ctx.ActorType.Returns(ActorType.BotAdmin);
        ctx.ActorId.Returns(Guid.NewGuid().ToString());
        ctx.TelegramUserId.Returns(42);
        return ctx;
    }

    private static IDateTime Clock()
    {
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(DateTimeOffset.UtcNow);
        return clock;
    }

    public void Dispose() => _db.Dispose();
}
