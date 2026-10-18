using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Admin;
using RooyanEventHandler.Application.Features.Platform;
using RooyanEventHandler.Application.Features.Registrations;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// F1 renewal cascade: renewing an ADMIN bot must re-subscribe its paired
/// CLIENT bots (close their stale rows, mirror the new window, reactivate) —
/// otherwise a renewed group stays half-red (admin green, client red).
/// </summary>
public sealed class RenewalCascadeTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _adminBotId = Guid.NewGuid();
    private readonly Guid _clientBotId = Guid.NewGuid();

    public RenewalCascadeTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        _db.BotInstances.Add(new BotInstance
        {
            Id = _adminBotId, BotUsername = "t_admin_bot",
            Status = BotInstanceStatus.Active
        });
        _db.BotInstances.Add(new BotInstance
        {
            Id = _clientBotId, BotUsername = "t_client_bot",
            AdminBotInstanceId = _adminBotId,
            Status = BotInstanceStatus.Deactivated // worker deactivated it after expiry
        });
        _db.SaveChanges();
    }

    private Plan SeedPlan(string code)
    {
        var plan = new Plan
        {
            Code = code, Name = code, Type = PlanType.Paid,
            BillingPeriodDays = 30, PriceRial = 3_500_000, IsActive = true
        };
        foreach (var key in FeatureKeys.Catalog)
        {
            plan.Features.Add(new PlanFeature
            {
                PlanId = plan.Id, FeatureKey = key, IsEnabled = false, LimitValue = null
            });
        }
        _db.Plans.Add(plan);
        _db.SaveChanges();
        return plan;
    }

    private static ICurrentContext PlatformContext()
    {
        var ctx = Substitute.For<ICurrentContext>();
        ctx.IsPlatformScope.Returns(true);
        ctx.ActorType.Returns(ActorType.PlatformOwner);
        ctx.ActorId.Returns(Guid.NewGuid().ToString());
        return ctx;
    }

    private static IDateTime Clock()
    {
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(DateTimeOffset.UtcNow);
        return clock;
    }

    private Subscription Sub(Guid botId, Plan plan, SubscriptionStatus status) => new()
    {
        BotInstanceId = botId, PlanId = plan.Id, Plan = plan,
        Status = status,
        StartsAt = DateTimeOffset.UtcNow.AddDays(-31),
        EndsAt = DateTimeOffset.UtcNow.AddMinutes(-1),
        GraceEndsAt = DateTimeOffset.UtcNow.AddDays(2)
    };

    [Fact]
    public async Task RenewingAdminBot_ReactivatesClients_AndMirrorsSubscription()
    {
        var oldPlan = SeedPlan("OLD" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant());
        var newPlan = SeedPlan("BASIC" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant());

        _db.Subscriptions.Add(Sub(_adminBotId, oldPlan, SubscriptionStatus.Expired));
        _db.Subscriptions.Add(Sub(_clientBotId, oldPlan, SubscriptionStatus.Expired));
        await _db.SaveChangesAsync();

        var handler = new CreateSubscriptionHandler(_db, PlatformContext(), Clock());
        var result = await handler.Handle(new CreateSubscriptionCommand
        {
            BotInstanceId = _adminBotId, PlanCode = newPlan.Code
        }, CancellationToken.None);

        _db.ChangeTracker.Clear();

        // Client bot: reactivated …
        var client = await _db.BotInstances.AsNoTracking().SingleAsync(b => b.Id == _clientBotId);
        Assert.Equal(BotInstanceStatus.Active, client.Status);

        // … stale row closed, new ACTIVE row mirrors the admin's window.
        var clientRows = await _db.Subscriptions.AsNoTracking()
            .Where(s => s.BotInstanceId == _clientBotId).ToListAsync();
        Assert.Equal(2, clientRows.Count);
        Assert.Equal(1, clientRows.Count(s => s.Status == SubscriptionStatus.Expired));
        var fresh = clientRows.Single(s => s.Status == SubscriptionStatus.Active);
        Assert.Equal(newPlan.Id, fresh.PlanId);

        var adminRow = await _db.Subscriptions.AsNoTracking().SingleAsync(s => s.Id == result.Id);
        Assert.True((fresh.EndsAt - adminRow.EndsAt).Duration() <= TimeSpan.FromSeconds(2));
        Assert.True((fresh.GraceEndsAt - adminRow.GraceEndsAt).Duration() <= TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task ClientWithNoSubscription_IsStillReactivated_OnAdminRenewal()
    {
        var newPlan = SeedPlan("PRO" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant());
        _db.Subscriptions.Add(Sub(_adminBotId, newPlan, SubscriptionStatus.Expired));
        await _db.SaveChangesAsync();

        var handler = new CreateSubscriptionHandler(_db, PlatformContext(), Clock());
        await handler.Handle(new CreateSubscriptionCommand
        {
            BotInstanceId = _adminBotId, PlanCode = newPlan.Code
        }, CancellationToken.None);

        _db.ChangeTracker.Clear();
        var client = await _db.BotInstances.AsNoTracking().SingleAsync(b => b.Id == _clientBotId);
        Assert.Equal(BotInstanceStatus.Active, client.Status);
        var clientRow = await _db.Subscriptions.AsNoTracking()
            .SingleAsync(s => s.BotInstanceId == _clientBotId);
        Assert.Equal(SubscriptionStatus.Active, clientRow.Status);
    }

    public void Dispose() => _db.Dispose();
}

/// <summary>F3: pending-payment cards must show WHO the money covers.</summary>
public sealed class PendingPaymentParticipantsTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _adminBotId = Guid.NewGuid();
    private readonly Guid _clientBotId = Guid.NewGuid();
    private readonly ICurrentContext _ctx = Substitute.For<ICurrentContext>();

    public PendingPaymentParticipantsTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        _ctx.BotInstanceId.Returns(_adminBotId);
        _ctx.ActorType.Returns(ActorType.BotAdmin);
        _ctx.ActorId.Returns("42");

        _db.BotInstances.Add(new BotInstance
        {
            Id = _clientBotId, BotUsername = "pp_client_bot",
            AdminBotInstanceId = _adminBotId, Status = BotInstanceStatus.Active
        });
    }

    private Payment SubmittedWithParticipants(
        out BotUser payer, out Domain.Entities.Event @event,
        (string First, string Last, int Pos, bool Main)[] people)
    {
        payer = new BotUser
        {
            BotInstanceId = _clientBotId, TelegramUserId = Random.Shared.Next(1000, 999999),
            FirstName = "Sara", LastName = "Ahmadi"
        };
        @event = new Domain.Entities.Event
        {
            BotInstanceId = _clientBotId, Name = "Trip", Capacity = 100, IsUnlimitedCapacity = false
        };
        var registration = new Registration
        {
            BotInstanceId = _clientBotId, EventId = @event.Id,
            BotUserId = payer.Id, ParticipantCount = people.Length
        };

        foreach (var (first, last, position, isMain) in people)
        {
            var person = new Person
            {
                BotInstanceId = _clientBotId, FirstName = first, LastName = last,
                PhoneNumberNormalized = $"0912{Random.Shared.Next(1000000, 9999999)}"
            };
            _db.Persons.Add(person);
            registration.Participants.Add(new RegistrationParticipant
            {
                PersonId = person.Id, Position = position, IsMain = isMain
            });
        }

        var payment = new Payment
        {
            BotInstanceId = _clientBotId, RegistrationId = registration.Id,
            InvoiceId = Guid.NewGuid(), Amount = 2_000_000, Status = PaymentStatus.ReceiptSubmitted
        };

        _db.BotUsers.Add(payer);
        _db.Events.Add(@event);
        _db.Registrations.Add(registration);
        _db.Payments.Add(payment);
        return payment;
    }

    [Fact]
    public async Task PendingPayment_ShowsLeaderFirst_ThenCompanions()
    {
        var payment = SubmittedWithParticipants(out _, out _,
        [
            ("Ali", "Karimi", 0, true),      // group leader
            ("Reza", "Moradi", 1, false),
            ("Hana", "Nazari", 2, false),
        ]);
        await _db.SaveChangesAsync();

        var result = await new ListPendingPaymentsHandler(_db, _ctx)
            .Handle(new ListPendingPaymentsQuery(), CancellationToken.None);

        var dto = Assert.Single(result, p => p.PaymentId == payment.Id);
        Assert.Equal(3, dto.ParticipantCount);
        Assert.Equal("Ali Karimi", dto.MainParticipantName);
        Assert.Equal(["Reza Moradi", "Hana Nazari"], dto.CompanionNames);
    }

    [Fact]
    public async Task SinglePersonRegistration_HasNoCompanions()
    {
        var payment = SubmittedWithParticipants(out _, out _,
        [
            ("Solo", "User", 0, true),
        ]);
        await _db.SaveChangesAsync();

        var result = await new ListPendingPaymentsHandler(_db, _ctx)
            .Handle(new ListPendingPaymentsQuery(), CancellationToken.None);

        var dto = Assert.Single(result, p => p.PaymentId == payment.Id);
        Assert.Equal(1, dto.ParticipantCount);
        Assert.Equal("Solo User", dto.MainParticipantName);
        Assert.Empty(dto.CompanionNames);
    }

    public void Dispose() => _db.Dispose();
}

/// <summary>F4 owner access: PlatformOwner CRUD + seeding + last-owner guard.</summary>
public sealed class OwnerAccessTests : IDisposable
{
    private readonly AppDbContext _db;

    public OwnerAccessTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);
    }

    private static ICurrentContext PlatformContext()
    {
        var ctx = Substitute.For<ICurrentContext>();
        ctx.IsPlatformScope.Returns(true);
        ctx.ActorType.Returns(ActorType.PlatformOwner);
        ctx.ActorId.Returns("seed");
        return ctx;
    }

    private UpsertPlatformOwnerHandler UpsertHandler() =>
        new(_db, PlatformContext(), Clock());

    private static IDateTime Clock()
    {
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(DateTimeOffset.UtcNow);
        return clock;
    }

    [Fact]
    public async Task Upsert_CreatesNewOwner_Active()
    {
        var dto = await UpsertHandler().Handle(new UpsertPlatformOwnerCommand
        {
            TelegramUserId = 8870350101, Username = "@Rouyan_support", DisplayName = "پشتیبانی رویان"
        }, CancellationToken.None);

        Assert.Equal(8870350101, dto.TelegramUserId);
        Assert.Equal("Rouyan_support", dto.Username); // @ stripped
        Assert.True(dto.IsActive);
    }

    [Fact]
    public async Task ReUpsert_ExistingOwner_Reactivates_AndRefreshesProfile()
    {
        var handler = UpsertHandler();

        // A second owner must exist so de-activation of the first is allowed
        // (last-active-owner guard is tested above).
        await handler.Handle(new UpsertPlatformOwnerCommand
        {
            TelegramUserId = 555, Username = "other", DisplayName = "Other"
        }, CancellationToken.None);

        var original = await handler.Handle(new UpsertPlatformOwnerCommand
        {
            TelegramUserId = 597797446, Username = "Lockhid", DisplayName = "Lockhid"
        }, CancellationToken.None);

        await new SetPlatformOwnerActiveHandler(_db, PlatformContext(), Clock())
            .Handle(new SetPlatformOwnerActiveCommand(original.Id, false), CancellationToken.None);

        var res = await handler.Handle(new UpsertPlatformOwnerCommand
        {
            TelegramUserId = 597797446, Username = "Lockhid", DisplayName = "Lockhid updated"
        }, CancellationToken.None);

        Assert.Equal(original.Id, res.Id);
        Assert.True(res.IsActive);
        Assert.Equal("Lockhid updated", res.DisplayName);

        // Re-upsert never creates a duplicate row.
        Assert.Equal(1, await _db.PlatformOwners.CountAsync(o => o.TelegramUserId == 597797446));
    }

    [Fact]
    public async Task Deactivating_LastActiveOwner_IsRefused()
    {
        var a = await UpsertHandler().Handle(new UpsertPlatformOwnerCommand
        {
            TelegramUserId = 111, Username = "a", DisplayName = "A"
        }, CancellationToken.None);
        var b = await UpsertHandler().Handle(new UpsertPlatformOwnerCommand
        {
            TelegramUserId = 222, Username = "b", DisplayName = "B"
        }, CancellationToken.None);

        await new SetPlatformOwnerActiveHandler(_db, PlatformContext(), Clock())
            .Handle(new SetPlatformOwnerActiveCommand(a.Id, false), CancellationToken.None);

        var handler = new SetPlatformOwnerActiveHandler(_db, PlatformContext(), Clock());
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            handler.Handle(new SetPlatformOwnerActiveCommand(b.Id, false), CancellationToken.None));
    }

    [Fact]
    public async Task Deactivating_NonLastOwner_Succeeds()
    {
        var a = await UpsertHandler().Handle(new UpsertPlatformOwnerCommand
        {
            TelegramUserId = 333, Username = "a", DisplayName = "A"
        }, CancellationToken.None);
        await UpsertHandler().Handle(new UpsertPlatformOwnerCommand
        {
            TelegramUserId = 444, Username = "b", DisplayName = "B"
        }, CancellationToken.None);

        var dto = await new SetPlatformOwnerActiveHandler(_db, PlatformContext(), Clock())
            .Handle(new SetPlatformOwnerActiveCommand(a.Id, false), CancellationToken.None);

        Assert.False(dto.IsActive);
    }

    [Fact]
    public async Task Seeder_PlatformOwners_CreatesBoth_KnownIds_Idempotently()
    {
        var seeder = new DatabaseSeeder(_db, Substitute.For<IPasswordHasher>(),
            NullLogger<DatabaseSeeder>.Instance);

        await seeder.SeedAsync(Substitute.For<Microsoft.Extensions.Configuration.IConfiguration>());

        Assert.Equal(1, await _db.PlatformOwners.CountAsync(o => o.TelegramUserId == 8870350101));
        Assert.Equal(1, await _db.PlatformOwners.CountAsync(o => o.TelegramUserId == 597797446));
        var support = await _db.PlatformOwners.FirstAsync(o => o.TelegramUserId == 8870350101);
        Assert.Equal("Rouyan_support", support.Username);

        // Seed-if-missing: second run repairs nothing.
        var snapshot = await _db.PlatformOwners.ToListAsync();
        await seeder.SeedAsync(Substitute.For<Microsoft.Extensions.Configuration.IConfiguration>());
        var after = await _db.PlatformOwners.AsNoTracking().ToListAsync();
        Assert.Equal(snapshot.Count, after.Count);
    }

    public void Dispose() => _db.Dispose();
}

/// <summary>F5: per-registration attendee list (client bot "my event" detail).</summary>
public sealed class RegistrationParticipantsEndpointTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _botId = Guid.NewGuid();
    private readonly ICurrentContext _ctx = Substitute.For<ICurrentContext>();

    public RegistrationParticipantsEndpointTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        _ctx.BotInstanceId.Returns(_botId);
        _ctx.ActorType.Returns(ActorType.PlatformOwner);
        _ctx.ActorId.Returns("svc");

        _db.BotInstances.Add(new BotInstance
        {
            Id = _botId, BotUsername = "rp_client_bot", Status = BotInstanceStatus.Active
        });
        _db.SaveChanges();
    }

    private Guid SeedRegistration(Domain.Entities.BotInstance bot, RegistrationStatus status)
    {
        var @event = new Domain.Entities.Event
        {
            BotInstanceId = bot.Id, Name = "E", Capacity = 10, IsUnlimitedCapacity = false
        };
        var user = new BotUser
        {
            BotInstanceId = bot.Id, TelegramUserId = 777, FirstName = "U", LastName = "X"
        };
        var registration = new Registration
        {
            BotInstanceId = bot.Id, EventId = @event.Id,
            BotUserId = user.Id, ParticipantCount = 2, Status = status
        };
        var leader = new Person
        {
            BotInstanceId = bot.Id, FirstName = "Ali", LastName = "Karimi",
            PhoneNumberNormalized = "09121111111"
        };
        var follower = new Person
        {
            BotInstanceId = bot.Id, FirstName = "Reza", LastName = "Moradi",
            PhoneNumberNormalized = "09122222222"
        };
        _db.Persons.AddRange(leader, follower);
        registration.Participants.Add(new RegistrationParticipant
        {
            PersonId = leader.Id, Position = 1, IsMain = true
        });
        registration.Participants.Add(new RegistrationParticipant
        {
            PersonId = follower.Id, Position = 2, IsMain = false
        });
        _db.Events.Add(@event);
        _db.BotUsers.Add(user);
        _db.Registrations.Add(registration);
        _db.SaveChanges();
        return registration.Id;
    }

    [Fact]
    public async Task Participants_LeaderFirst_WithIsMainFlags()
    {
        var registrationId = SeedRegistration(
            await _db.BotInstances.AsNoTracking().SingleAsync(b => b.Id == _botId),
            RegistrationStatus.Confirmed);

        var rows = await new ListRegistrationParticipantsHandler(_db, _ctx)
            .Handle(new ListRegistrationParticipantsQuery(registrationId), CancellationToken.None);

        Assert.Equal(2, rows.Count);
        Assert.Equal("Ali", rows[0].FirstName);
        Assert.True(rows[0].IsMain);
        Assert.Equal("Reza", rows[1].FirstName);
        Assert.False(rows[1].IsMain);
    }

    [Fact]
    public async Task OtherBotsRegistration_Returns404()
    {
        var otherBot = new BotInstance { BotUsername = "other_bot", Status = BotInstanceStatus.Active };
        _db.BotInstances.Add(otherBot);
        await _db.SaveChangesAsync();

        var registrationId = SeedRegistration(otherBot, RegistrationStatus.Confirmed);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            new ListRegistrationParticipantsHandler(_db, _ctx)
                .Handle(new ListRegistrationParticipantsQuery(registrationId), CancellationToken.None));
    }

    public void Dispose() => _db.Dispose();
}
