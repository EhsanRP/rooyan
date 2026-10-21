using System.Reflection;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Events;
using RooyanEventHandler.Application.Features.Payments;
using RooyanEventHandler.Domain.Common;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Jobs;
using RooyanEventHandler.Infrastructure.Limits;
using RooyanEventHandler.Infrastructure.Notifications;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Caps-notifications roadmap phase (decisions 2026-10-19/20):
/// - G1  lock-in: one reached cap never disturbs the others' indexes;
/// - G2  registrations-after-expiry platform toggle (default blocked, grace always open,
///       master-switch independent, deactivated bot always closed);
/// - G3  exact-boundary cap notifications to tenant admins (AllAdmins scope);
/// - G5  platform-owner fan-out (PlatformOwners scope sent via the tenant admin bot);
/// - master-switch independence of the notifications (decision 2);
/// - G4  tenant subscription card values (extras raise effective caps, null = unlimited).
/// </summary>
public sealed class CapsAndGateTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _botId = Guid.NewGuid();
    private int _phoneSeq = 7_300_000;

    private static PlanEnforcementOptions LimitsOn => new() { EnforcementEnabled = true };
    private static PlanEnforcementOptions LimitsOff => new() { EnforcementEnabled = false };

    public CapsAndGateTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        _db.BotInstances.Add(new BotInstance
        {
            Id = _botId, Name = "CapsBot", BotUsername = "caps_admin_" + Guid.NewGuid().ToString("N")[..6],
            Status = BotInstanceStatus.Active
        });
        Save();
    }
    // ─── G1: cap independence lock ──────────────────────────────────────

    [Fact]
    public async Task CapIndependence_EventCapFull_RegistrationCapsStayOpen()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxActiveEvents, true, 2L),
            (FeatureKeys.MaxTotalParticipants, true, 10L));

        var svc = new FeatureLimitService(_db, LimitsOn);

        // Event cap reached exactly (usage == cap → the NEXT create is rejected).
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svc.EnsureWithinLimitAsync(_botId, FeatureKeys.MaxActiveEvents, currentUsage: 2));

        // The OTHER index is untouched: the participant quota still lets the
        // 10th slot through just before its own cap (at usage == cap it closes).
        await svc.EnsureWithinLimitAsync(_botId, FeatureKeys.MaxTotalParticipants, currentUsage: 9);

        // Registration gate is fully open for an ACTIVE subscription.
        await svc.EnsureRegistrationAllowedAsync(_botId);

        // The master write-probe shows no block code and the subscription stayed Active.
        Assert.Null(await svc.GetWriteBlockCodeAsync(_botId, forCreate: false));
        Assert.All(_db.Subscriptions.Local.Concat(
            await _db.Subscriptions.ToListAsync()), s => Assert.Equal(SubscriptionStatus.Active, s.Status));
    }

    // ─── G2: registrations-after-expiry toggle ──────────────────────────

    [Fact]
    public async Task RegistrationGate_Expired_FullExpiry_DefaultBlocked_Throws()
    {
        SeedBot(BotInstanceStatus.Active);
        SeedExpiredSubscription();

        var svc = new FeatureLimitService(_db, LimitsOn);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svc.EnsureRegistrationAllowedAsync(_botId));
        Assert.Equal("RegistrationPostExpiryBlocked", ex.Code);
    }

    [Fact]
    public async Task RegistrationGate_Expired_MasterSwitchOff_StillBlocked()
    {
        // G2 decision 1: the toggle is NOT governed by the numeric-enforcement switch.
        SeedBot(BotInstanceStatus.Active);
        SeedExpiredSubscription();

        var svc = new FeatureLimitService(_db, LimitsOff);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svc.EnsureRegistrationAllowedAsync(_botId));
        Assert.Equal("RegistrationPostExpiryBlocked", ex.Code);
    }

    [Fact]
    public async Task RegistrationGate_Expired_AllowedToggle_Passes()
    {
        SeedBot(BotInstanceStatus.Active);
        SeedExpiredSubscription();
        SeedPlatformSetting("allowed");

        var svc = new FeatureLimitService(_db, LimitsOn);

        await svc.EnsureRegistrationAllowedAsync(_botId);
    }

    [Fact]
    public async Task RegistrationGate_GracePeriod_AlwaysOpen_EvenWhenBlocked()
    {
        SeedBot(BotInstanceStatus.Active);
        SeedGraceSubscription();
        SeedPlatformSetting("blocked");

        var svc = new FeatureLimitService(_db, LimitsOn);

        await svc.EnsureRegistrationAllowedAsync(_botId);
    }

    [Fact]
    public async Task RegistrationGate_NoSubscriptionRow_Passes()
    {
        // Dormant tenants never subscribed: access = Active, gate irrelevant.
        var svc = new FeatureLimitService(_db, LimitsOn);

        await svc.EnsureRegistrationAllowedAsync(_botId);
    }

    [Fact]
    public async Task RegistrationGate_DeactivatedBot_Throws_EvenWhenMasterOff()
    {
        _db.BotInstances.First(b => b.Id == _botId).Status = BotInstanceStatus.Deactivated;
        Save();

        var svcOff = new FeatureLimitService(_db, LimitsOff);
        var exOff = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svcOff.EnsureRegistrationAllowedAsync(_botId));
        Assert.Equal("BotDeactivated", exOff.Code);

        var svcOn = new FeatureLimitService(_db, LimitsOn);
        var exOn = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            svcOn.EnsureRegistrationAllowedAsync(_botId));
        Assert.Equal("BotDeactivated", exOn.Code);
    }

    [Theory]
    [InlineData("allowed")]
    [InlineData("blocked")]
    public async Task PlatformSettings_GetSet_RoundTripAndValidation(string value)
    {
        // Seeders create nothing here; the setter upserts create-if-missing.
        var ctx = Substitute.For<ICurrentContext>();
        ctx.IsPlatformScope.Returns(true);
        ctx.ActorType.Returns(ActorType.PlatformAdminUser);
        ctx.ActorId.Returns("platform-admin");
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(DateTimeOffset.UtcNow);

        await new RooyanEventHandler.Application.Features.Platform.SetRegistrationsAfterExpiryHandler(_db, ctx, clock)
            .Handle(new RooyanEventHandler.Application.Features.Platform.SetRegistrationsAfterExpiryCommand(value),
                CancellationToken.None);

        Assert.Equal(value, await _db.PlatformSettings
            .Where(s => s.Key == RooyanEventHandler.Application.Features.Platform.PlatformSettingKeys.RegistrationsAfterExpiryKey)
            .Select(s => s.Value)
            .SingleAsync());
    }

    [Fact]
    public async Task PlatformSettings_SetInvalidValue_Throws()
    {
        var ctx = Substitute.For<ICurrentContext>();
        ctx.IsPlatformScope.Returns(true);
        ctx.ActorType.Returns(ActorType.PlatformAdminUser);
        ctx.ActorId.Returns("platform-admin");

        var validator = new RooyanEventHandler.Application.Features.Platform.SetRegistrationsAfterExpiryValidator();
        var result = await validator.ValidateAsync(
            new RooyanEventHandler.Application.Features.Platform.SetRegistrationsAfterExpiryCommand("open"),
            CancellationToken.None);

        Assert.False(result.IsValid);
        Assert.Empty(_db.PlatformSettings.ToList());
    }

    [Fact]
    public async Task PlatformSettings_Get_NonPlatformScope_Forbidden()
    {
        var ctx = Substitute.For<ICurrentContext>();
        ctx.IsPlatformScope.Returns(false);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            new RooyanEventHandler.Application.Features.Platform.GetRegistrationsAfterExpiryHandler(_db, ctx)
                .Handle(new RooyanEventHandler.Application.Features.Platform.GetRegistrationsAfterExpiryQuery(),
                    CancellationToken.None));
    }

    // ─── G3: exact-boundary notifications (unit: the notifier itself) ────

    [Fact]
    public async Task CapNotifier_ExactBoundary_QueuesAdminAndOwnerRows()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxTotalEvents, true, 5L));
        var (notifier, clock) = CreateNotifier();

        await notifier.NotifyIfReachedAsync(_botId, FeatureKeys.MaxTotalEvents, usageAfter: 5);

        var rows = await _db.Notifications.ToListAsync();
        Assert.Equal(2, rows.Count);

        var admin = rows.Single(n => n.RecipientScope == RecipientScopeType.AllAdmins);
        Assert.Equal("PlanLimitReached", admin.NotificationKey);
        Assert.Equal(_botId, admin.BotInstanceId);
        Assert.Equal("\u0631\u0648\u06cc\u062f\u0627\u062f", JsonString(admin.PayloadJson, "CapTitle")); // «رویداد»
        Assert.Equal(clock.UtcNow, admin.ScheduledAt);
        Assert.Equal(NotificationStatus.Scheduled, admin.Status);

        var owner = rows.Single(n => n.RecipientScope == RecipientScopeType.PlatformOwners);
        Assert.Equal("OwnerCapReached", owner.NotificationKey);
        Assert.Equal("CapsBot", JsonString(owner.PayloadJson, "TenantName"));
    }

    [Fact]
    public async Task CapNotifier_ParticipantCap_UsesParticipantTitle()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxTotalParticipants, true, 50L));
        var (notifier, _) = CreateNotifier();

        await notifier.NotifyIfReachedAsync(_botId, FeatureKeys.MaxTotalParticipants, usageAfter: 50);

        var rows = await _db.Notifications.ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(
            "\u062b\u0628\u062a\u200c\u0646\u0627\u0645\u06cc", JsonString(r.PayloadJson, "CapTitle"))); // «ثبت‌نامی»
    }

    [Fact]
    public async Task CapNotifier_BelowOrAboveBoundary_DoesNothing()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxActiveEvents, true, 3L));
        var (notifier, _) = CreateNotifier();

        await notifier.NotifyIfReachedAsync(_botId, FeatureKeys.MaxActiveEvents, usageAfter: 2);
        // usage > cap must not spam either (the gate rejected that attempt anyway).
        await notifier.NotifyIfReachedAsync(_botId, FeatureKeys.MaxActiveEvents, usageAfter: 4);

        Assert.Empty(await _db.Notifications.ToListAsync());
    }

    [Fact]
    public async Task CapNotifier_DisabledCap_DoesNothing()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxActiveEvents, false, 2L));
        var (notifier, _) = CreateNotifier();

        await notifier.NotifyIfReachedAsync(_botId, FeatureKeys.MaxActiveEvents, usageAfter: 2);

        Assert.Empty(await _db.Notifications.ToListAsync());
    }

    [Fact]
    public async Task CapNotifier_NoSubscription_DoesNothing()
    {
        var (notifier, _) = CreateNotifier();

        await notifier.NotifyIfReachedAsync(_botId, FeatureKeys.MaxTotalEvents, usageAfter: 7);

        Assert.Empty(await _db.Notifications.ToListAsync());
    }

    [Fact]
    public async Task CapNotifier_MasterSwitchOff_StillQueues()
    {
        // Owner decision 2: notifications are informational — they fire even while
        // numeric enforcement is dormant (plan row is what matters, not the switch).
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxEventsPerPeriod, true, 4L));
        var notifier = new CapReachedNotifier(
            _db, new FeatureLimitService(_db, LimitsOff), StaticClock());

        await notifier.NotifyIfReachedAsync(_botId, FeatureKeys.MaxEventsPerPeriod, usageAfter: 4);

        Assert.Equal(2, (await _db.Notifications.ToListAsync()).Count);
    }

    [Fact]
    public async Task CapNotifier_NeverThrows_WhenTenantBotMissing()
    {
        var (notifier, _) = CreateNotifier();
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxActiveEvents, true, 2L));

        // Notifier must never break the caller even for unknown tenants.
        await notifier.NotifyIfReachedAsync(Guid.NewGuid(), FeatureKeys.MaxActiveEvents, usageAfter: 2);
    }

    // ─── G3 end-to-end: CreateEvent reaches the cap exactly ──────────────

    [Fact]
    public async Task CreateEvent_SecondEventReachesPeriodCap_QueuesNotifications()
    {
        SeedSubscription(SubscriptionStatus.Active,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30),
            (FeatureKeys.MaxEventsPerPeriod, true, 2L));
        var notifier = new RecordingNotifier();
        var handler = new CreateEventHandler(_db, AdminContext(), StaticClock(),
            new FeatureLimitService(_db, LimitsOn), notifier);

        // 1st create → 1 used, below cap: no boundary call yet.
        await handler.Handle(new CreateEventCommand
        {
            Name = "First", Capacity = 50, PriceRial = 10_000, DateText = "1405/01/15", TimeText = "10:00"
        }, CancellationToken.None);
        Assert.DoesNotContain(notifier.Calls, c =>
            c.FeatureKey == FeatureKeys.MaxEventsPerPeriod && c.UsageAfter >= 2);

        // 2nd create → 2 used, EXACTLY at cap: the boundary call fires.
        await handler.Handle(new CreateEventCommand
        {
            Name = "Second", Capacity = 50, PriceRial = 10_000, DateText = "1405/01/15", TimeText = "10:00"
        }, CancellationToken.None);
        var reach = Assert.Single(notifier.Calls,
            c => c.FeatureKey == FeatureKeys.MaxEventsPerPeriod && c.UsageAfter == 2);
    }

    // ─── G3 end-to-end: ApprovePayment completes participant caps ────────

    [Fact]
    public async Task ApprovePayment_ExactParticipantCapBoundaries_QueuesNotifications()
    {
        var (adminBotId, clientBot) = SeedTenantPair();
        var plan = SeedPlan(
            (FeatureKeys.MaxParticipantsPerEvent, true, 5L),
            (FeatureKeys.MaxTotalParticipants, true, 10L));
        _db.Subscriptions.Add(new Subscription
        {
            BotInstanceId = adminBotId, PlanId = plan.Id, Plan = plan,
            Status = SubscriptionStatus.Active,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-1),
            EndsAt = DateTimeOffset.UtcNow.AddDays(30),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(33)
        });
        Save();

        var ev = new Event
        {
            BotInstanceId = adminBotId, Name = "ApproveBound", Capacity = 1000,
            IsUnlimitedCapacity = false, PriceRial = 0, Status = EventStatus.Active
        };
        _db.Events.Add(ev);
        var user = new BotUser
        {
            BotInstanceId = clientBot.Id, TelegramUserId = 8_230_001, FirstName = "Per", LastName = "Event"
        };
        _db.BotUsers.Add(user);
        Save();

        // 4 confirmed attendee rows on the event (per-event cap 5 → approval hits it).
        var prior = new Registration
        {
            BotInstanceId = clientBot.Id, EventId = ev.Id, BotUserId = user.Id,
            Status = RegistrationStatus.Confirmed, ParticipantCount = 4,
            OriginalAmount = 0, FinalAmount = 0
        };
        _db.Registrations.Add(prior);
        var pending = new Registration
        {
            BotInstanceId = clientBot.Id, EventId = ev.Id, BotUserId = user.Id,
            Status = RegistrationStatus.ReceiptSubmitted, ParticipantCount = 1,
            OriginalAmount = 0, FinalAmount = 0
        };
        _db.Registrations.Add(pending);
        Save();

        // Like the real flow, attendee rows exist from START (confirmation only
        // flips the status); the per-event cap count = RegistrationParticipant rows.
        for (var i = 0; i < 4; i++)
        {
            var person = _db.Persons.Add(new Person
            {
                BotInstanceId = clientBot.Id, FirstName = "Per", LastName = $"B{i}",
                PhoneNumber = NextPhone(), PhoneNumberNormalized = NextPhone()
            }).Entity;
            _db.RegistrationParticipants.Add(new RegistrationParticipant
            {
                RegistrationId = prior.Id, PersonId = person.Id, Position = i, IsMain = i == 0
            });
        }
        var pendingPerson = _db.Persons.Add(new Person
        {
            BotInstanceId = clientBot.Id, FirstName = "New", LastName = "Main",
            PhoneNumber = NextPhone(), PhoneNumberNormalized = NextPhone()
        }).Entity;
        _db.RegistrationParticipants.Add(new RegistrationParticipant
        {
            RegistrationId = pending.Id, PersonId = pendingPerson.Id, Position = 0, IsMain = true
        });
        Save();

        // Period usage so far: 4 of 10 — the approval brings it to 5 (below 10).
        var invoice = new Invoice
        {
            RegistrationId = pending.Id, BotInstanceId = clientBot.Id,
            Status = InvoiceStatus.Active, OriginalAmount = 0, DiscountAmount = 0, FinalAmount = 0,
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };
        _db.Invoices.Add(invoice);
        Save();
        var payment = new Payment
        {
            RegistrationId = pending.Id, InvoiceId = invoice.Id, BotInstanceId = clientBot.Id,
            Status = PaymentStatus.ReceiptSubmitted, Amount = 0,
            SubmittedAt = DateTimeOffset.UtcNow.AddMinutes(-5)
        };
        _db.Payments.Add(payment);
        Save();

        var notifier = new RecordingNotifier();
        var handler = new PaymentReviewHandlers(_db, AdminContext(adminBotId), StaticClock(),
            new FeatureLimitService(_db, LimitsOn), notifier);

        var result = await handler.Handle(new ApprovePaymentCommand { PaymentId = payment.Id },
            CancellationToken.None);

        Assert.Equal(PaymentStatus.Approved, result.Status);
        Assert.Equal(2, notifier.Calls.Count);

        var perEvent = notifier.Calls.Single(c => c.FeatureKey == FeatureKeys.MaxParticipantsPerEvent);
        Assert.Equal(5, perEvent.UsageAfter);      // 4 attendee rows + 1 approved = cap EXACTLY

        var perPeriod = notifier.Calls.Single(c => c.FeatureKey == FeatureKeys.MaxTotalParticipants);
        Assert.Equal(5, perPeriod.UsageAfter);     // 4 + 1 = 5 of cap 10: below — the REAL notifier no-ops here

        // Cap resolution was anchored on the ADMIN bot (subscription's home).
        Assert.All(notifier.Calls, c => Assert.Equal(adminBotId, c.BotId));
    }

    // ─── G5: delivery worker expands PlatformOwners scope ────────────────

    [Fact]
    public async Task DeliveryWorker_PlatformOwnersScope_FansOutToActiveOwnersViaAdminBot()
    {
        var o1 = _db.PlatformOwners.Add(new PlatformOwner { TelegramUserId = 5_100_001, IsActive = true }).Entity;
        var o2 = _db.PlatformOwners.Add(new PlatformOwner { TelegramUserId = 5_100_002, IsActive = true }).Entity;
        _db.PlatformOwners.Add(new PlatformOwner { TelegramUserId = 5_100_003, IsActive = false });
        Save();

        var notification = new Notification
        {
            BotInstanceId = _botId,
            NotificationKey = "OwnerCapReached",
            RecipientScope = RecipientScopeType.PlatformOwners,
            RecipientId = null,
            PayloadJson = "{}"
        };

        var recipients = await InvokeResolveRecipientsAsync(notification);

        Assert.Contains((BotUserId: (Guid?)null, TelegramUserId: o1.TelegramUserId, SendViaBotId: _botId), recipients!);
        Assert.Contains((BotUserId: (Guid?)null, TelegramUserId: o2.TelegramUserId, SendViaBotId: _botId), recipients!);
        Assert.Equal(2, recipients!.Count);
    }

    private async Task<List<(Guid? BotUserId, long TelegramUserId, Guid SendViaBotId)>> InvokeResolveRecipientsAsync(
        Notification notification)
    {
        var method = typeof(NotificationDeliveryWorker).GetMethod(
            "ResolveRecipientsAsync", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        var task = (Task<List<(Guid? BotUserId, long TelegramUserId, Guid SendViaBotId)>>)method!.Invoke(
            null, [_db, notification, CancellationToken.None])!;
        return await task;
    }

    // ─── G4: tenant subscription card ───────────────────────────────────

    [Fact]
    public async Task TenantSubscriptionView_Active_WithExtras_AndUnlimitedCaps()
    {
        var plan = SeedPlan(
            (FeatureKeys.MaxEventsPerPeriod, true, 2L),      // +1 extra → 3
            (FeatureKeys.MaxActiveEvents, true, 2L),
            (FeatureKeys.MaxTotalEvents, false, null),       // disabled → unlimited (null)
            (FeatureKeys.MaxTotalParticipants, true, 20L));  // +5 → 25
        _db.Subscriptions.Add(new Subscription
        {
            BotInstanceId = _botId, PlanId = plan.Id, Plan = plan,
            Status = SubscriptionStatus.Active,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-2),
            EndsAt = DateTimeOffset.UtcNow.AddDays(28),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(31),
            ExtraEvents = 1,
            ExtraParticipants = 5
        });

        // Usage: 3 events this period (1 of them completed), 5 confirmed slots.
        await SeedEventAsync("InPeriod1", EventStatus.Completed);
        await SeedEventAsync("InPeriod2", EventStatus.Active);
        var user = SeedBotUser();
        var capEvent = await SeedEventAsync("ConsumesCap", EventStatus.Active);
        await SeedConfirmedSlotsAsync(capEvent.Id, user.Id, 5);

        var dto = await new RooyanEventHandler.Application.Features.Limit.GetTenantSubscriptionHandler(
                _db, AdminContext(), new FeatureLimitService(_db, LimitsOn))
            .Handle(new RooyanEventHandler.Application.Features.Limit.GetTenantSubscriptionQuery(),
                CancellationToken.None);

        Assert.Equal("Quota", dto.PlanName);
        Assert.Equal("\u0641\u0639\u0627\u0644", dto.Status); // «فعال»
        Assert.NotNull(dto.EndsAt);
        Assert.Equal(3, dto.EventsHeldThisPeriod);
        Assert.Equal(3, dto.MaxEventsThisPeriod);       // 2 cap + 1 extra
        Assert.Equal(5, dto.ParticipantsUsedThisPeriod);
        Assert.Equal(25, dto.MaxParticipantsThisPeriod); // 20 cap + 5 extras
        Assert.Equal(2, dto.ActiveEvents);
        Assert.Equal(2, dto.MaxActiveEvents);
        Assert.Equal(3, dto.TotalEvents);
        Assert.Null(dto.MaxTotalEvents);                 // disabled → unlimited
    }

    [Fact]
    public async Task TenantSubscriptionView_Expired_CapsNull_StatusExpired()
    {
        var plan = SeedPlan(
            (FeatureKeys.MaxEventsPerPeriod, true, 2L),
            (FeatureKeys.MaxTotalParticipants, true, 20L));
        _db.Subscriptions.Add(new Subscription
        {
            BotInstanceId = _botId, PlanId = plan.Id, Plan = plan,
            Status = SubscriptionStatus.Expired,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-60),
            EndsAt = DateTimeOffset.UtcNow.AddDays(-30),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(-27)
        });
        Save();
        await SeedEventAsync("Old", EventStatus.Active);

        var dto = await new RooyanEventHandler.Application.Features.Limit.GetTenantSubscriptionHandler(
                _db, AdminContext(), new FeatureLimitService(_db, LimitsOn))
            .Handle(new RooyanEventHandler.Application.Features.Limit.GetTenantSubscriptionQuery(),
                CancellationToken.None);

        Assert.Equal("\u0645\u0646\u0642\u0636\u06cc", dto.Status); // «منقضی»
        // Expired plans must not show stale values as capacities.
        Assert.Null(dto.MaxEventsThisPeriod);
        Assert.Null(dto.MaxParticipantsThisPeriod);
    }

    [Fact]
    public async Task TenantSubscriptionView_NoSubscription_StatusNone()
    {
        var dto = await new RooyanEventHandler.Application.Features.Limit.GetTenantSubscriptionHandler(
                _db, AdminContext(), new FeatureLimitService(_db, LimitsOn))
            .Handle(new RooyanEventHandler.Application.Features.Limit.GetTenantSubscriptionQuery(),
                CancellationToken.None);

        Assert.Equal("\u0628\u062f\u0648\u0646 \u0627\u0634\u062a\u0631\u0627\u06a9", dto.Status); // «بدون اشتراک»
        Assert.Null(dto.PlanName);
    }

    // ─── Recording stub ─────────────────────────────────────────────────

    private static string JsonString(string payloadJson, string property)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(payloadJson);
        return doc.RootElement.GetProperty(property).GetString()!;
    }

    private sealed record RecordingCall(Guid BotId, string FeatureKey, long UsageAfter);

    /// <summary>Records the exact calls CreateEvent/PaymentReview would make.</summary>
    private sealed class RecordingNotifier : ICapReachedNotifier
    {
        public readonly List<RecordingCall> Calls = [];

        public Task NotifyIfReachedAsync(Guid botInstanceId, string featureKey, long usageAfter,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(new RecordingCall(botInstanceId, featureKey, usageAfter));
            return Task.CompletedTask;
        }
    }

    // ─── Helpers ────────────────────────────────────────────────────────

    private (CapReachedNotifier Notifier, IDateTime Clock) CreateNotifier()
    {
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(DateTimeOffset.UtcNow);
        return (new CapReachedNotifier(_db, new FeatureLimitService(_db, LimitsOn), clock), clock);
    }

    private static IDateTime StaticClock()
    {
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(DateTimeOffset.UtcNow);
        return clock;
    }

    private ICurrentContext AdminContext(Guid? botId = null)
    {
        var ctx = Substitute.For<ICurrentContext>();
        ctx.BotInstanceId.Returns(botId ?? _botId);
        ctx.ActorType.Returns(ActorType.BotAdmin);
        ctx.ActorId.Returns(Guid.NewGuid().ToString());
        ctx.TelegramUserId.Returns(42);
        return ctx;
    }

    private void SeedPlatformSetting(string value)
    {
        _db.PlatformSettings.Add(new PlatformSetting
        {
            Key = RooyanEventHandler.Application.Features.Platform.PlatformSettingKeys.RegistrationsAfterExpiryKey,
            Value = value
        });
        Save();
    }

    private void SeedBot(BotInstanceStatus status)
    {
        _db.BotInstances.First(b => b.Id == _botId).Status = status;
        Save();
    }

    private void SeedExpiredSubscription()
    {
        var plan = SeedPlan((FeatureKeys.MaxTotalEvents, true, 10L));
        _db.Subscriptions.Add(new Subscription
        {
            BotInstanceId = _botId, PlanId = plan.Id, Plan = plan,
            Status = SubscriptionStatus.Expired,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-60),
            EndsAt = DateTimeOffset.UtcNow.AddDays(-30),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(-27)
        });
        Save();
    }

    private void SeedGraceSubscription()
    {
        var plan = SeedPlan((FeatureKeys.MaxTotalEvents, true, 10L));
        _db.Subscriptions.Add(new Subscription
        {
            BotInstanceId = _botId, PlanId = plan.Id, Plan = plan,
            Status = SubscriptionStatus.GracePeriod,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-60),
            EndsAt = DateTimeOffset.UtcNow.AddDays(-30),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(5)
        });
        Save();
    }

    private void SeedSubscription(
        SubscriptionStatus status,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        params (string Key, bool Enabled, long? Limit)[] features)
    {
        var plan = SeedPlan(features);
        _db.Subscriptions.Add(new Subscription
        {
            BotInstanceId = _botId, PlanId = plan.Id, Plan = plan,
            Status = status, StartsAt = startsAt, EndsAt = endsAt,
            GraceEndsAt = endsAt.AddDays(3)
        });
        Save();
    }

    /// <summary>
    /// Stamps CreatedAt/UpdatedAt for Added entities then saves SYNCHRONOUSLY:
    /// the production stamping lives in the SaveChangesAsync override the sync
    /// path skips, and several filters/countings here depend on real timestamps.
    /// </summary>
    private void Save()
    {
        foreach (var entry in _db.ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = DateTimeOffset.UtcNow;
                entry.Entity.UpdatedAt = entry.Entity.CreatedAt;
            }
        }
        _db.SaveChanges();
    }

    private (Guid AdminBotId, BotInstance ClientBot) SeedTenantPair()
    {
        var adminBot = _db.BotInstances.Add(new BotInstance
        {
            Id = Guid.NewGuid(),
            Name = "TenantAdmin_" + Guid.NewGuid().ToString("N")[..6],
            BotUsername = "tenant_admin_" + Guid.NewGuid().ToString("N")[..6],
            Status = BotInstanceStatus.Active
        }).Entity;
        var clientBot = _db.BotInstances.Add(new BotInstance
        {
            Id = Guid.NewGuid(),
            Name = "TenantClient_" + Guid.NewGuid().ToString("N")[..6],
            BotUsername = "tenant_client_" + Guid.NewGuid().ToString("N")[..6],
            AdminBotInstanceId = adminBot.Id,
            Status = BotInstanceStatus.Active
        }).Entity;
        Save();
        return (adminBot.Id, clientBot);
    }

    private Plan SeedPlan(params (string Key, bool Enabled, long? Limit)[] features)
    {
        var plan = new Plan
        {
            Code = "CAP_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            Name = "Quota", Type = PlanType.Paid, BillingPeriodDays = 30, IsActive = true
        };
        foreach (var (key, enabled, limit) in features)
        {
            plan.Features.Add(new PlanFeature
            {
                PlanId = plan.Id, FeatureKey = key, IsEnabled = enabled, LimitValue = limit
            });
        }
        _db.Plans.Add(plan);
        Save();
        return plan;
    }

    private async Task<Event> SeedEventAsync(string name, EventStatus status)
    {
        var ev = new Event
        {
            BotInstanceId = _botId, Name = name, Capacity = 1000,
            IsUnlimitedCapacity = false, PriceRial = 0, Status = status
        };
        _db.Events.Add(ev);
        await _db.SaveChangesAsync();
        return ev;
    }

    private BotUser SeedBotUser()
    {
        var user = new BotUser
        {
            BotInstanceId = _botId, TelegramUserId = 8_240_007, FirstName = "Card", LastName = "User"
        };
        _db.BotUsers.Add(user);
        Save();
        return user;
    }

    private string NextPhone() => $"0913{_phoneSeq++:D7}";

    private async Task SeedConfirmedSlotsAsync(Guid eventId, Guid userId, int slots)
    {
        var reg = new Registration
        {
            BotInstanceId = _botId, EventId = eventId, BotUserId = userId,
            Status = RegistrationStatus.Confirmed, ParticipantCount = slots,
            OriginalAmount = 0, FinalAmount = 0
        };
        _db.Registrations.Add(reg);
        await _db.SaveChangesAsync();
    }

    public void Dispose() => _db.Dispose();
}
