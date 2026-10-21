using Microsoft.EntityFrameworkCore;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Events;
using RooyanEventHandler.Application.Features.Platform;
using RooyanEventHandler.Application.Features.Registrations;
using RooyanEventHandler.Contracts.Registrations;
using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Limits;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Coverage for the two period-scoped plan quotas that back the Trial/Basic/Pro
/// tiers (spec §17): <c>MaxEventsPerPeriod</c> (non-deleted events created inside
/// the current subscription window) and <c>MaxTotalParticipants</c> (confirmed
/// participant slots inside the window), plus the per-event and per-registration
/// ceilings enforced alongside them.
/// Quotas reset on renewal because both count rows with
/// <c>CreatedAt &gt;= subscription.StartsAt</c>.
/// </summary>
public sealed class PeriodQuotaTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _botId = Guid.NewGuid();
    private int _phoneSeq = 4_100_000;

    private static PlanEnforcementOptions LimitsOn => new() { EnforcementEnabled = true };

    /// <summary>Cap notifications are out of scope here (stubbed; covered in CapsAndGateTests).</summary>
    private static readonly ICapReachedNotifier NoCaps = Substitute.For<ICapReachedNotifier>();

    public PeriodQuotaTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        _db.BotInstances.Add(new BotInstance
        {
            Id = _botId, BotUsername = "quota_bot_" + Guid.NewGuid().ToString("N")[..8],
            Status = BotInstanceStatus.Active
        });
        _db.SaveChanges();
    }

    // ─── MaxEventsPerPeriod ─────────────────────────────────────────────

    [Fact]
    public async Task PeriodEventCap_SecondAllowed_ThirdBlocked()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxEventsPerPeriod, true, 2));

        await CreateEventAsync("First");
        await CreateEventAsync("Second");

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => CreateEventAsync("Third"));
        Assert.Equal("PlanLimitExceeded", ex.Code);
    }

    [Fact]
    public async Task PeriodEventCap_DeletedEventDoesNotConsumeQuota()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxEventsPerPeriod, true, 2));

        var doomed = await SeedEventAsync("Doomed");
        await SeedEventAsync("Keeper");

        // Soft delete (spec §0): the row stays, the global filter hides it.
        _db.Events.Remove(doomed);
        await _db.SaveChangesAsync();

        // Would throw (usage 2 >= 2) if the deleted row were still counted.
        var result = await CreateEventAsync("Replacement");
        Assert.NotEqual(Guid.Empty, result.EventId);
    }

    [Fact]
    public async Task PeriodEventCap_PreviousPeriodEventsDoNotConsumeQuota()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-10), DateTimeOffset.UtcNow.AddDays(20),
            (FeatureKeys.MaxEventsPerPeriod, true, 2));

        var old1 = await SeedEventAsync("Old1");
        var old2 = await SeedEventAsync("Old2");
        await BackdateAsync(old1, DateTimeOffset.UtcNow.AddDays(-20));
        await BackdateAsync(old2, DateTimeOffset.UtcNow.AddDays(-20));

        // Both old rows predate the subscription window, so the quota is empty.
        await CreateEventAsync("New1");
        await CreateEventAsync("New2");
    }

    [Fact]
    public async Task PeriodEventCap_RenewalResetsQuota()
    {
        const string code = "RENEWEVT";
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-10), DateTimeOffset.UtcNow.AddDays(20),
            code,
            (FeatureKeys.MaxEventsPerPeriod, true, 2));

        var first = await CreateEventAsync("First");
        await CreateEventAsync("Second");
        await Assert.ThrowsAsync<BusinessRuleException>(() => CreateEventAsync("Third"));

        // Move the two capped events into the previous period, then renew.
        await BackdateAsync(await _db.Events.FindAsync(first.EventId), DateTimeOffset.UtcNow.AddDays(-5));
        var second = await _db.Events.FirstAsync(e => e.Name == "Second");
        await BackdateAsync(second, DateTimeOffset.UtcNow.AddDays(-5));
        await RenewAsync(code);

        var result = await CreateEventAsync("AfterRenewal");
        Assert.NotEqual(Guid.Empty, result.EventId);
    }

    [Fact]
    public async Task PeriodEventCap_DisabledCap_AllowsUnlimitedEvents()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxEventsPerPeriod, false, 2));

        await CreateEventAsync("One");
        await CreateEventAsync("Two");
        await CreateEventAsync("Three");
    }

    [Fact]
    public async Task PeriodEventCap_NoSubscription_Unrestricted()
    {
        await CreateEventAsync("One");
        await CreateEventAsync("Two");
        await CreateEventAsync("Three");
    }

    // ─── MaxTotalParticipants ───────────────────────────────────────────

    [Fact]
    public async Task ParticipantQuota_NineteenthSlotPasses_TwentyFirstBlocked()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxTotalParticipants, true, 20));

        var ev = await SeedEventAsync();
        var user = await SeedUserAsync();
        await SeedConfirmedSlotsAsync(ev.Id, user.Id, 19);

        // 19 existing + 1 requested = 20 total: exactly at the cap, allowed.
        var ok = await StartRegistrationAsync(ev.Id);
        Assert.NotEqual(Guid.Empty, ok.RegistrationId);

        // Confirm it so the window now holds 20 slots; the next one must fail.
        var pending = await _db.Registrations.FindAsync(ok.RegistrationId);
        pending!.Status = RegistrationStatus.Confirmed;
        await _db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => StartRegistrationAsync(ev.Id));
        Assert.Equal("PlanLimitExceeded", ex.Code);
    }

    [Fact]
    public async Task ParticipantQuota_CompanionsCountAsSeparateSlots()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxTotalParticipants, true, 20));

        var ev = await SeedEventAsync();
        var user = await SeedUserAsync();
        await SeedConfirmedSlotsAsync(ev.Id, user.Id, 19);

        // 19 existing + 2 requested (main + companion) = 21 > 20: blocked.
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => StartRegistrationAsync(ev.Id, companions: 1));
        Assert.Equal("PlanLimitExceeded", ex.Code);
    }

    [Fact]
    public async Task ParticipantQuota_CompanionsAllowedBelowCap()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxTotalParticipants, true, 20));

        var ev = await SeedEventAsync();
        var user = await SeedUserAsync();
        await SeedConfirmedSlotsAsync(ev.Id, user.Id, 18);

        // 18 existing + 2 requested = 20 total: exactly at the cap, allowed.
        var result = await StartRegistrationAsync(ev.Id, companions: 1);
        Assert.Equal(2, result.ParticipantCount);
    }

    [Fact]
    public async Task ParticipantQuota_OnlyConfirmedRegistrationsCount()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxTotalParticipants, true, 20));

        var ev = await SeedEventAsync();
        var user = await SeedUserAsync();

        // 70 slots stuck mid-flow or dead: none of them may consume the quota.
        var nonConfirmed = new[]
        {
            RegistrationStatus.Started,
            RegistrationStatus.CollectCompanions,
            RegistrationStatus.InvoiceCreated,
            RegistrationStatus.AwaitingReceipt,
            RegistrationStatus.ReceiptSubmitted,
            RegistrationStatus.Cancelled,
            RegistrationStatus.Rejected
        };
        foreach (var status in nonConfirmed)
        {
            await SeedRegistrationAsync(ev.Id, user.Id, slots: 10, status);
        }

        var result = await StartRegistrationAsync(ev.Id);
        Assert.NotEqual(Guid.Empty, result.RegistrationId);
    }

    [Fact]
    public async Task ParticipantQuota_PreviousPeriodSlotsDoNotCount()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-10), DateTimeOffset.UtcNow.AddDays(20),
            (FeatureKeys.MaxTotalParticipants, true, 20));

        var ev = await SeedEventAsync();
        var user = await SeedUserAsync();
        var old = await SeedRegistrationAsync(ev.Id, user.Id, slots: 20, RegistrationStatus.Confirmed);
        await BackdateAsync(old, DateTimeOffset.UtcNow.AddDays(-20));

        var result = await StartRegistrationAsync(ev.Id);
        Assert.NotEqual(Guid.Empty, result.RegistrationId);
    }

    [Fact]
    public async Task ParticipantQuota_RenewalResetsQuota()
    {
        const string code = "RENEWPART";
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-10), DateTimeOffset.UtcNow.AddDays(20),
            code,
            (FeatureKeys.MaxTotalParticipants, true, 20));

        var ev = await SeedEventAsync();
        var user = await SeedUserAsync();
        var full = await SeedRegistrationAsync(ev.Id, user.Id, slots: 20, RegistrationStatus.Confirmed);
        await Assert.ThrowsAsync<BusinessRuleException>(() => StartRegistrationAsync(ev.Id));

        // Move the 20 slots into the previous period, then renew.
        await BackdateAsync(full, DateTimeOffset.UtcNow.AddDays(-5));
        await RenewAsync(code);

        var result = await StartRegistrationAsync(ev.Id);
        Assert.NotEqual(Guid.Empty, result.RegistrationId);
    }

    [Fact]
    public async Task ParticipantQuota_DisabledCap_AllowsBeyondQuota()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxTotalParticipants, false, 20));

        var ev = await SeedEventAsync();
        var user = await SeedUserAsync();
        await SeedConfirmedSlotsAsync(ev.Id, user.Id, 50);

        var result = await StartRegistrationAsync(ev.Id, companions: 2);
        Assert.Equal(3, result.ParticipantCount);
    }

    // ─── MaxParticipantsPerEvent ────────────────────────────────────────

    [Fact]
    public async Task PerEventCap_BlocksAtCeiling_AllowsBelow()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxParticipantsPerEvent, true, 5));

        var ev = await SeedEventAsync();
        var user = await SeedUserAsync();
        await SeedConfirmedSlotsWithParticipantsAsync(ev.Id, user.Id, 4);

        // 4 existing + 1 requested = 5: allowed.
        var ok = await StartRegistrationAsync(ev.Id);
        var pending = await _db.Registrations.FindAsync(ok.RegistrationId);
        pending!.Status = RegistrationStatus.Confirmed;
        await _db.SaveChangesAsync();
        _db.RegistrationParticipants.Add(new RegistrationParticipant
        {
            RegistrationId = pending.Id,
            PersonId = (await SeedPersonAsync()).Id,
            Position = 0,
            IsMain = true
        });
        await _db.SaveChangesAsync();

        // 5 existing + 1 requested = 6 > 5: blocked.
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => StartRegistrationAsync(ev.Id));
        Assert.Equal("PlanLimitExceeded", ex.Code);
    }

    [Fact]
    public async Task PerEventCap_Disabled_IgnoresOverfill()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxParticipantsPerEvent, false, 5));

        var ev = await SeedEventAsync();
        var user = await SeedUserAsync();
        await SeedConfirmedSlotsWithParticipantsAsync(ev.Id, user.Id, 10);

        var result = await StartRegistrationAsync(ev.Id);
        Assert.NotEqual(Guid.Empty, result.RegistrationId);
    }

    [Fact]
    public async Task CreateEvent_PerEventCapacityCeiling_BlocksOversizedEvent()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxParticipantsPerEvent, true, 50));

        var svc = new FeatureLimitService(_db, LimitsOn);
        var handler = new CreateEventHandler(_db, AdminContext(), Clock(), svc, NoCaps);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => handler.Handle(new CreateEventCommand
        {
            Name = "TooBig", Capacity = 100, PriceRial = 10_000,
            DateText = "1405/01/01", TimeText = "18:00"
        }, CancellationToken.None));
        Assert.Equal("PlanLimitExceeded", ex.Code);

        // Exactly at the ceiling is allowed.
        var ok = await handler.Handle(new CreateEventCommand
        {
            Name = "Fits", Capacity = 50, PriceRial = 10_000,
            DateText = "1405/01/01", TimeText = "18:00"
        }, CancellationToken.None);
        Assert.NotEqual(Guid.Empty, ok.EventId);
    }

    // ─── MaxParticipantsPerRegistration ─────────────────────────────────

    [Fact]
    public async Task PerRegistrationCap_BlocksTooManyCompanions()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxParticipantsPerRegistration, true, 2));

        var ev = await SeedEventAsync();
        await SeedUserAsync();

        // 1 main + 2 companions = 3 people > cap of 2.
        await Assert.ThrowsAsync<BusinessRuleException>(
            () => StartRegistrationAsync(ev.Id, companions: 2));
    }

    [Fact]
    public async Task PerRegistrationCap_AllowsExactlyAtCeiling()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxParticipantsPerRegistration, true, 2));

        var ev = await SeedEventAsync();
        await SeedUserAsync();

        var result = await StartRegistrationAsync(ev.Id, companions: 1);
        Assert.Equal(2, result.ParticipantCount);
    }

    // ─── Helpers ────────────────────────────────────────────────────────

    private void SeedSubscription(
        SubscriptionStatus status,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        params (string Key, bool Enabled, long? Limit)[] features)
        => SeedSubscription(status, startsAt, endsAt,
            "TEST_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), features);

    private void SeedSubscription(
        SubscriptionStatus status,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        string planCode,
        params (string Key, bool Enabled, long? Limit)[] features)
    {
        var plan = new Plan
        {
            Code = planCode,
            Name = "QuotaTest",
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
            BotInstanceId = _botId,
            PlanId = plan.Id,
            Plan = plan,
            Status = status,
            StartsAt = startsAt,
            EndsAt = endsAt,
            GraceEndsAt = endsAt.AddDays(3)
        });
        _db.SaveChanges();
    }

    /// <summary>Renews the subscription (closes the current row, opens a new period starting now).</summary>
    private async Task RenewAsync(string planCode)
    {
        var platform = Substitute.For<ICurrentContext>();
        platform.IsPlatformScope.Returns(true);
        platform.ActorType.Returns(ActorType.PlatformAdminUser);
        platform.ActorId.Returns("platform");

        await new CreateSubscriptionHandler(_db, platform, Clock()).Handle(
            new CreateSubscriptionCommand { BotInstanceId = _botId, PlanCode = planCode },
            CancellationToken.None);
    }

    private Task<RooyanEventHandler.Contracts.Events.CreateEventResult> CreateEventAsync(string name) =>
        new CreateEventHandler(_db, AdminContext(), Clock(), new FeatureLimitService(_db, LimitsOn), NoCaps)
            .Handle(new CreateEventCommand
            {
                Name = name,
                Capacity = 1000,
                PriceRial = 10_000,
                DateText = "1405/01/01",
                TimeText = "18:00"
            }, CancellationToken.None);

    private async Task<Event> SeedEventAsync(string name = "QuotaEvent")
    {
        var ev = new Event
        {
            BotInstanceId = _botId,
            Name = name,
            Capacity = 1000,
            IsUnlimitedCapacity = false,
            PriceRial = 10_000,
            Status = EventStatus.Active
        };
        _db.Events.Add(ev);
        await _db.SaveChangesAsync();
        return ev;
    }

    private async Task<BotUser> SeedUserAsync(long telegramId = 777001)
    {
        var user = new BotUser
        {
            BotInstanceId = _botId,
            TelegramUserId = telegramId,
            FirstName = "Quota",
            LastName = "User"
        };
        _db.BotUsers.Add(user);
        await _db.SaveChangesAsync();
        return user;
    }

    private async Task<Person> SeedPersonAsync()
    {
        var digits = $"0912{_phoneSeq++:D7}";
        var person = new Person
        {
            BotInstanceId = _botId,
            FirstName = "Slot",
            LastName = "Person",
            PhoneNumber = digits,
            PhoneNumberNormalized = digits
        };
        _db.Persons.Add(person);
        await _db.SaveChangesAsync();
        return person;
    }

    private async Task<Registration> SeedRegistrationAsync(
        Guid eventId, Guid userId, int slots, RegistrationStatus status)
    {
        var reg = new Registration
        {
            BotInstanceId = _botId,
            EventId = eventId,
            BotUserId = userId,
            Status = status,
            ParticipantCount = slots,
            OriginalAmount = 0,
            FinalAmount = 0
        };
        _db.Registrations.Add(reg);
        await _db.SaveChangesAsync();
        return reg;
    }

    /// <summary>Confirmed slots without attendee rows (enough for the slot-sum quota).</summary>
    private async Task SeedConfirmedSlotsAsync(Guid eventId, Guid userId, int slots)
        => await SeedRegistrationAsync(eventId, userId, slots, RegistrationStatus.Confirmed);

    /// <summary>Confirmed slots WITH attendee rows (needed for the per-event row count).</summary>
    private async Task SeedConfirmedSlotsWithParticipantsAsync(Guid eventId, Guid userId, int slots)
    {
        var reg = await SeedRegistrationAsync(eventId, userId, slots, RegistrationStatus.Confirmed);
        for (var i = 0; i < slots; i++)
        {
            var person = await SeedPersonAsync();
            _db.RegistrationParticipants.Add(new RegistrationParticipant
            {
                RegistrationId = reg.Id,
                PersonId = person.Id,
                Position = i,
                IsMain = i == 0
            });
        }

        await _db.SaveChangesAsync();
    }

    private Task<StartRegistrationResult> StartRegistrationAsync(Guid eventId, int companions = 0)
    {
        var comps = new List<ParticipantInputDto>();
        for (var i = 0; i < companions; i++)
        {
            comps.Add(new ParticipantInputDto($"Companion{i}", "Family", UniquePhone()));
        }

        return new StartRegistrationHandler(_db, UserContext(), Clock(), new FeatureLimitService(_db, LimitsOn))
            .Handle(new StartRegistrationCommand
            {
                EventId = eventId,
                MainParticipant = new ParticipantInputDto("Main", "User", UniquePhone()),
                Companions = comps
            }, CancellationToken.None);
    }

    private string UniquePhone() => $"0912{_phoneSeq++:D7}";

    private async Task BackdateAsync(BaseEntity? entity, DateTimeOffset when)
    {
        // SaveChanges only stamps CreatedAt on Added rows, so post-hoc
        // backdating survives the Modified save and simulates older periods.
        entity!.CreatedAt = when;
        await _db.SaveChangesAsync();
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

    private ICurrentContext UserContext()
    {
        var ctx = Substitute.For<ICurrentContext>();
        ctx.BotInstanceId.Returns(_botId);
        ctx.ActorType.Returns(ActorType.BotUser);
        ctx.ActorId.Returns(Guid.NewGuid().ToString());
        ctx.TelegramUserId.Returns(777001);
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
