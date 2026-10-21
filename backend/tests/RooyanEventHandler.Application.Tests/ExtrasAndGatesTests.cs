using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Limits;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Coverage for the owner-bot quota adjustments wiring into the limit service
/// (effective limit = plan cap + ExtraEvents/ExtraParticipants) and the
/// reshuffled expiry gates: registration stays open after expiry, ONLY the
/// owner's deactivate kill-switch stops it; receipt review stays gated.
/// </summary>
public sealed class ExtrasAndGatesTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _botId = Guid.NewGuid();

    private static PlanEnforcementOptions LimitsOn => new() { EnforcementEnabled = true };

    public ExtrasAndGatesTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);
    }

    /// <summary>Seeds one active subscription with the given period feature row.</summary>
    private void SeedSubscription(string featureKey, bool enabled, long? limit, int extraDays = 0,
        int extraEvents = 0, int extraParticipants = 0, SubscriptionStatus status = SubscriptionStatus.Active)
    {
        var plan = new Plan
        {
            Code = "EG_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            Name = "Test",
            Type = PlanType.Paid,
            BillingPeriodDays = 30,
            IsActive = true
        };
        plan.Features.Add(new PlanFeature
        {
            PlanId = plan.Id,
            FeatureKey = featureKey,
            IsEnabled = enabled,
            LimitValue = limit
        });

        _db.Plans.Add(plan);
        _db.Subscriptions.Add(new Subscription
        {
            BotInstanceId = _botId,
            PlanId = plan.Id,
            Plan = plan,
            Status = status,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-2),
            EndsAt = DateTimeOffset.UtcNow.AddDays(28),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(31),
            ExtraDays = extraDays,
            ExtraEvents = extraEvents,
            ExtraParticipants = extraParticipants
        });
        _db.SaveChanges();
    }

    private void SeedExpiredSubscription()
    {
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
            BotInstanceId = _botId,
            PlanId = plan.Id,
            Plan = plan,
            Status = SubscriptionStatus.Expired,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-60),
            EndsAt = DateTimeOffset.UtcNow.AddDays(-30),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(-27)
        });
        _db.SaveChanges();
    }

    private void SeedBot(BotInstanceStatus status)
    {
        _db.BotInstances.Add(new BotInstance
        {
            Id = _botId,
            Name = "GateBot",
            BotUsername = "gate_bot",
            TelegramBotId = "gate_bot",
            BotTokenEncrypted = "enc",
            Status = status
        });
        _db.SaveChanges();
    }

    [Fact]
    public async Task GetAsync_MaxEventsPerPeriod_IncludesOwnerExtras()
    {
        SeedSubscription(FeatureKeys.MaxEventsPerPeriod, enabled: true, limit: 2, extraEvents: 3);

        var svc = new FeatureLimitService(_db, LimitsOn);
        var limit = await svc.GetAsync(_botId, FeatureKeys.MaxEventsPerPeriod);

        Assert.True(limit.IsEnabled);
        Assert.Equal(5, limit.LimitValue);
    }

    [Fact]
    public async Task GetAsync_MaxTotalParticipants_IncludesOwnerExtras()
    {
        SeedSubscription(FeatureKeys.MaxTotalParticipants, enabled: true, limit: 150, extraParticipants: 40);

        var svc = new FeatureLimitService(_db, LimitsOn);
        var limit = await svc.GetAsync(_botId, FeatureKeys.MaxTotalParticipants);

        Assert.True(limit.IsEnabled);
        Assert.Equal(190, limit.LimitValue);
    }

    [Fact]
    public async Task EnsureWithinLimit_MasterSwitchOff_NeverThrows()
    {
        // Enforcement master OFF = numeric caps fully dormant (deployment-day flip pending).
        SeedSubscription(FeatureKeys.MaxEventsPerPeriod, enabled: true, limit: 2);

        var svc = new FeatureLimitService(_db, new PlanEnforcementOptions { EnforcementEnabled = false });

        await svc.EnsureWithinLimitAsync(_botId, FeatureKeys.MaxEventsPerPeriod, currentUsage: 999);
    }

    [Fact]
    public async Task EnsureWithinLimit_MasterSwitchOn_ExceedsEffectiveCap_Throws()
    {
        SeedSubscription(FeatureKeys.MaxEventsPerPeriod, enabled: true, limit: 2, extraEvents: 3);

        var svc = new FeatureLimitService(_db, LimitsOn);

        await svc.EnsureWithinLimitAsync(_botId, FeatureKeys.MaxEventsPerPeriod, currentUsage: 4);  // < 5 ok
        await Assert.ThrowsAsync<BusinessRuleException>(() => svc.EnsureWithinLimitAsync(
            _botId, FeatureKeys.MaxEventsPerPeriod, currentUsage: 5));
    }

    [Fact]
    public async Task EnsureRegistrationAllowed_ExpiredSubscription_BlockedByDefault()
    {
        // G2 (owner decision 2026-10-19): after a FULL expiry the platform toggle
        // Registrations.AfterExpiry governs; its DEFAULT is "blocked" — the old
        // always-open behaviour needs the owner to enable the toggle explicitly.
        SeedBot(BotInstanceStatus.Active);
        SeedExpiredSubscription();

        var svc = new FeatureLimitService(_db, LimitsOn);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svc.EnsureRegistrationAllowedAsync(_botId));
        Assert.Equal("RegistrationPostExpiryBlocked", ex.Code);
    }

    [Fact]
    public async Task EnsureRegistrationAllowed_ExpiredSubscription_AllowedTogglePasses()
    {
        // G2: the platform toggle "allowed" keeps the old open behaviour.
        SeedBot(BotInstanceStatus.Active);
        SeedExpiredSubscription();
        _db.PlatformSettings.Add(new RooyanEventHandler.Domain.Entities.PlatformSetting
        {
            Key = RooyanEventHandler.Application.Features.Platform.PlatformSettingKeys.RegistrationsAfterExpiryKey,
            Value = "allowed"
        });
        _db.SaveChanges();

        var svc = new FeatureLimitService(_db, LimitsOn);

        await svc.EnsureRegistrationAllowedAsync(_botId);
    }

    [Fact]
    public async Task EnsureRegistrationAllowed_DeactivatedBot_Throws()
    {
        // The owner's manual kill-switch DOES stop registrations.
        SeedBot(BotInstanceStatus.Deactivated);
        SeedSubscription(FeatureKeys.MaxEventsPerPeriod, enabled: true, limit: 2);

        var svc = new FeatureLimitService(_db, LimitsOn);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svc.EnsureRegistrationAllowedAsync(_botId));
        Assert.Equal("BotDeactivated", ex.Code);
    }

    [Fact]
    public async Task EnsureBotWritable_ExpiredSubscription_Throws()
    {
        // Receipt review (and other writes) stay blocked after expiry.
        SeedBot(BotInstanceStatus.Active);
        SeedExpiredSubscription();

        var svc = new FeatureLimitService(_db, LimitsOn);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svc.EnsureBotWritableAsync(_botId));
        Assert.Equal("SubscriptionExpired", ex.Code);
    }

    public void Dispose() => _db.Dispose();
}
