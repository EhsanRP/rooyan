using Microsoft.EntityFrameworkCore;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Features.Admin;
using RooyanEventHandler.Application.Features.Discounts;
using RooyanEventHandler.Application.Features.Payments;
using RooyanEventHandler.Application.Features.Participants;
using RooyanEventHandler.Application.Features.Registrations;
using RooyanEventHandler.Application.Features.Statistics;
using RooyanEventHandler.Contracts.Registrations;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Comprehensive tenant isolation tests ensuring that:
/// 1. TenantA admin/client CANNOT see TenantB data (cross-tenant isolation)
/// 2. TenantA admin CAN see TenantA client data (intra-tenant visibility)
/// </summary>
public sealed class TenantIsolationTests : IDisposable
{
    private readonly AppDbContext _db;

    // Tenant A
    private readonly Guid _adminA = Guid.NewGuid();
    private readonly Guid _clientA = Guid.NewGuid();
    private readonly ICurrentContext _ctxAdminA = Substitute.For<ICurrentContext>();
    private readonly ICurrentContext _ctxClientA = Substitute.For<ICurrentContext>();

    // Tenant B
    private readonly Guid _adminB = Guid.NewGuid();
    private readonly Guid _clientB = Guid.NewGuid();
    private readonly ICurrentContext _ctxAdminB = Substitute.For<ICurrentContext>();
    private readonly ICurrentContext _ctxClientB = Substitute.For<ICurrentContext>();

    public TenantIsolationTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        // Seed BotInstances for Tenant A
        _db.BotInstances.Add(new BotInstance
        {
            Id = _adminA, BotUsername = "admin_a_bot",
            Status = BotInstanceStatus.Active
        });
        _db.BotInstances.Add(new BotInstance
        {
            Id = _clientA, BotUsername = "client_a_bot",
            AdminBotInstanceId = _adminA, Status = BotInstanceStatus.Active
        });

        // Seed BotInstances for Tenant B
        _db.BotInstances.Add(new BotInstance
        {
            Id = _adminB, BotUsername = "admin_b_bot",
            Status = BotInstanceStatus.Active
        });
        _db.BotInstances.Add(new BotInstance
        {
            Id = _clientB, BotUsername = "client_b_bot",
            AdminBotInstanceId = _adminB, Status = BotInstanceStatus.Active
        });

        // Setup context mocks
        SetupContext(_ctxAdminA, _adminA, ActorType.BotAdmin, 1001);
        SetupContext(_ctxClientA, _clientA, ActorType.BotUser, 2001);
        SetupContext(_ctxAdminB, _adminB, ActorType.BotAdmin, 3001);
        SetupContext(_ctxClientB, _clientB, ActorType.BotUser, 4001);
    }

    // ─── CROSS-TENANT ISOLATION: Admin A cannot see Tenant B data ───────────

    [Fact]
    public async Task AdminA_CannotSee_AdminB_PendingPayments()
    {
        SeedTenantB_Payment();

        var result = await new ListPendingPaymentsHandler(_db, _ctxAdminA)
            .Handle(new ListPendingPaymentsQuery(), CancellationToken.None);

        Assert.Empty(result);
    }

    [Fact]
    public async Task AdminA_CannotSee_AdminB_PendingEdits()
    {
        SeedTenantB_EditRequest();

        var result = await new ListPendingEditRequestsHandler(_db, _ctxAdminA)
            .Handle(new ListPendingEditRequestsQuery(), CancellationToken.None);

        Assert.Empty(result);
    }

    [Fact]
    public async Task AdminA_CannotSee_AdminB_Participants()
    {
        var ev = SeedTenantB_EventWithParticipants();

        var result = await new ListEventParticipantsHandler(_db, _ctxAdminA)
            .Handle(new ListEventParticipantsQuery { EventId = ev.Id, Page = 1, PageSize = 50 },
                CancellationToken.None);

        Assert.Equal(0, result.TotalCount);
        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task AdminA_CannotSee_AdminB_Statistics()
    {
        SeedTenantB_Payment();
        SeedTenantB_EventWithParticipants();

        var result = await new GetStatisticsHandler(_db, _ctxAdminA)
            .Handle(new GetStatisticsQuery(), CancellationToken.None);

        Assert.Equal(0, result.TotalIncomeRial);
        Assert.Equal(0, result.TotalRegistrations);
        Assert.Equal(0, result.TotalEvents);
    }

    [Fact]
    public async Task AdminA_CannotSee_AdminB_Discounts()
    {
        SeedTenantB_Discount();

        var result = await new ListDiscountsHandler(_db, _ctxAdminA)
            .Handle(new ListDiscountsQuery(), CancellationToken.None);

        Assert.Empty(result);
    }

    [Fact]
    public async Task AdminA_CannotSearch_AdminB_Participants()
    {
        SeedTenantB_EventWithParticipants();

        var result = await new SearchParticipantsHandler(_db, _ctxAdminA)
            .Handle(new SearchParticipantsQuery { Page = 1, PageSize = 50 }, CancellationToken.None);

        Assert.Equal(0, result.TotalCount);
        Assert.Empty(result.Items);
    }

    // ─── CROSS-TENANT ISOLATION: Client A cannot see Tenant B data ──────────

    [Fact]
    public async Task ClientA_CannotApply_AdminB_Discount()
    {
        var discount = SeedTenantB_Discount();
        var reg = SeedTenantB_RegistrationWithInvoice();

        // Client A context tries to apply Tenant B's registration → ForbiddenException (user not found for this bot)
        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            new ApplyDiscountHandler(_db, _ctxClientA, new FixedDateTime())
                .Handle(new ApplyDiscountCommand
                {
                    RegistrationId = reg.Id,
                    Code = discount.Code
                }, CancellationToken.None));

        // Either ForbiddenException (user check) or NotFoundException/BusinessRuleException (discount check)
        Assert.True(ex is Common.ForbiddenException or Common.NotFoundException or Common.BusinessRuleException);
    }

    [Fact]
    public async Task ClientA_CannotConfirm_AdminB_Registration()
    {
        var reg = SeedTenantB_Registration();

        // Client A context tries to confirm Tenant B's registration → ForbiddenException (user not found)
        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            new ConfirmRegistrationHandler(_db, _ctxClientA, new FixedDateTime())
                .Handle(new ConfirmRegistrationCommand { RegistrationId = reg.Id },
                    CancellationToken.None));

        Assert.True(ex is Common.ForbiddenException or Common.NotFoundException);
    }

    // ─── INTRA-TENANT VISIBILITY: Admin A CAN see Client A data ─────────────

    [Fact]
    public async Task AdminA_CanSee_ClientA_PendingPayments()
    {
        SeedTenantA_Payment();

        var result = await new ListPendingPaymentsHandler(_db, _ctxAdminA)
            .Handle(new ListPendingPaymentsQuery(), CancellationToken.None);

        var payment = Assert.Single(result);
        Assert.Equal(500_000L, payment.Amount);
    }

    [Fact]
    public async Task AdminA_CanSee_ClientA_PendingEdits()
    {
        SeedTenantA_EditRequest();

        var result = await new ListPendingEditRequestsHandler(_db, _ctxAdminA)
            .Handle(new ListPendingEditRequestsQuery(), CancellationToken.None);

        Assert.Single(result);
    }

    [Fact]
    public async Task AdminA_CanSee_ClientA_Participants()
    {
        var ev = SeedTenantA_EventWithParticipants();

        var result = await new ListEventParticipantsHandler(_db, _ctxAdminA)
            .Handle(new ListEventParticipantsQuery { EventId = ev.Id, Page = 1, PageSize = 50 },
                CancellationToken.None);

        Assert.Equal(2, result.TotalCount);
    }

    [Fact]
    public async Task AdminA_CanSee_ClientA_Statistics()
    {
        SeedTenantA_ApprovedPayment();
        SeedTenantA_EventWithParticipants();

        var result = await new GetStatisticsHandler(_db, _ctxAdminA)
            .Handle(new GetStatisticsQuery(), CancellationToken.None);

        Assert.True(result.TotalIncomeRial > 0);
        Assert.Equal(2, result.TotalRegistrations);
        Assert.True(result.TotalEvents >= 1);
    }

    [Fact]
    public async Task AdminA_CanSearch_ClientA_Participants()
    {
        SeedTenantA_EventWithParticipants();

        var result = await new SearchParticipantsHandler(_db, _ctxAdminA)
            .Handle(new SearchParticipantsQuery { Page = 1, PageSize = 50 }, CancellationToken.None);

        Assert.Equal(2, result.TotalCount);
    }

    // ─── INTRA-TENANT VISIBILITY: Client A CAN see Admin A data ─────────────

    [Fact]
    public async Task ClientA_CanStartRegistration_For_AdminA_Event()
    {
        var ev = SeedTenantA_Event();
        var user = SeedTenantA_User();

        var result = await new StartRegistrationHandler(_db, _ctxClientA, new FixedDateTime(),
                new FakeFeatureLimitService())
            .Handle(new StartRegistrationCommand
            {
                EventId = ev.Id,
                MainParticipant = new ParticipantInputDto("Test", "User", "09121234567")
            }, CancellationToken.None);

        Assert.True(result.OriginalAmount > 0);
    }

    // ─── Helper: Seed data for Tenant A ─────────────────────────────────────

    private Domain.Entities.Event SeedTenantA_Event()
    {
        var ev = new Domain.Entities.Event
        {
            BotInstanceId = _adminA, Name = "Event A",
            Capacity = 100, IsUnlimitedCapacity = false,
            PriceRial = 100_000, Status = EventStatus.Active
        };
        _db.Events.Add(ev);
        _db.SaveChanges();
        return ev;
    }

    private BotUser SeedTenantA_User()
    {
        var user = new BotUser
        {
            BotInstanceId = _clientA, TelegramUserId = 2001,
            FirstName = "UserA", LastName = "Test"
        };
        _db.BotUsers.Add(user);
        _db.SaveChanges();
        return user;
    }

    private void SeedTenantA_Payment()
    {
        var user = SeedTenantA_User();
        var ev = SeedTenantA_Event();
        var registration = new Registration
        {
            BotInstanceId = _clientA, EventId = ev.Id,
            BotUserId = user.Id, ParticipantCount = 1,
            OriginalAmount = 500_000, FinalAmount = 500_000
        };
        _db.Registrations.Add(registration);

        var invoice = new Invoice
        {
            BotInstanceId = _clientA, RegistrationId = registration.Id,
            Status = InvoiceStatus.Active, OriginalAmount = 500_000,
            FinalAmount = 500_000, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };
        _db.Invoices.Add(invoice);
        registration.InvoiceId = invoice.Id;

        var payment = new Payment
        {
            BotInstanceId = _clientA, RegistrationId = registration.Id,
            InvoiceId = invoice.Id, Amount = 500_000,
            Status = PaymentStatus.ReceiptSubmitted
        };
        _db.Payments.Add(payment);

        var person = new Person
        {
            BotInstanceId = _clientA, FirstName = "UserA", LastName = "Test",
            PhoneNumberNormalized = "09121234567"
        };
        _db.Persons.Add(person);
        registration.Participants.Add(new RegistrationParticipant
        {
            PersonId = person.Id, Position = 0, IsMain = true
        });

        _db.SaveChanges();
    }

    private void SeedTenantA_ApprovedPayment()
    {
        var user = SeedTenantA_User();
        var ev = SeedTenantA_Event();
        var registration = new Registration
        {
            BotInstanceId = _clientA, EventId = ev.Id,
            BotUserId = user.Id, ParticipantCount = 1,
            OriginalAmount = 500_000, FinalAmount = 500_000,
            Status = RegistrationStatus.Confirmed
        };
        _db.Registrations.Add(registration);

        var invoice = new Invoice
        {
            BotInstanceId = _clientA, RegistrationId = registration.Id,
            Status = InvoiceStatus.Paid, OriginalAmount = 500_000,
            FinalAmount = 500_000, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };
        _db.Invoices.Add(invoice);
        registration.InvoiceId = invoice.Id;

        var payment = new Payment
        {
            BotInstanceId = _clientA, RegistrationId = registration.Id,
            InvoiceId = invoice.Id, Amount = 500_000,
            Status = PaymentStatus.Approved
        };
        _db.Payments.Add(payment);

        var person = new Person
        {
            BotInstanceId = _clientA, FirstName = "UserA", LastName = "Test",
            PhoneNumberNormalized = "09121234567"
        };
        _db.Persons.Add(person);
        registration.Participants.Add(new RegistrationParticipant
        {
            PersonId = person.Id, Position = 0, IsMain = true
        });

        _db.SaveChanges();
    }

    private void SeedTenantA_EditRequest()
    {
        var user = SeedTenantA_User();
        var ev = SeedTenantA_Event();
        var registration = new Registration
        {
            BotInstanceId = _clientA, EventId = ev.Id,
            BotUserId = user.Id, ParticipantCount = 1
        };
        _db.Registrations.Add(registration);
        _db.RegistrationEditRequests.Add(new RegistrationEditRequest
        {
            BotInstanceId = _clientA, RegistrationId = registration.Id,
            RequestedByBotUserId = user.Id,
            Status = RegistrationEditRequestStatus.Pending
        });
        _db.SaveChanges();
    }

    private Domain.Entities.Event SeedTenantA_EventWithParticipants()
    {
        var ev = SeedTenantA_Event();
        var user = SeedTenantA_User();
        var registration = new Registration
        {
            BotInstanceId = _clientA, EventId = ev.Id,
            BotUserId = user.Id, ParticipantCount = 2,
            Status = RegistrationStatus.Confirmed
        };
        _db.Registrations.Add(registration);

        for (var i = 0; i < 2; i++)
        {
            var person = new Person
            {
                BotInstanceId = _clientA,
                FirstName = $"P{i}", LastName = "A",
                PhoneNumberNormalized = $"09120000{i}"
            };
            _db.Persons.Add(person);
            registration.Participants.Add(new RegistrationParticipant
            {
                PersonId = person.Id, Position = i, IsMain = i == 0
            });
        }

        _db.SaveChanges();
        return ev;
    }

    // ─── Helper: Seed data for Tenant B ─────────────────────────────────────

    private Domain.Entities.Event SeedTenantB_Event()
    {
        var ev = new Domain.Entities.Event
        {
            BotInstanceId = _adminB, Name = "Event B",
            Capacity = 100, IsUnlimitedCapacity = false,
            PriceRial = 200_000, Status = EventStatus.Active
        };
        _db.Events.Add(ev);
        _db.SaveChanges();
        return ev;
    }

    private BotUser SeedTenantB_User()
    {
        var user = new BotUser
        {
            BotInstanceId = _clientB, TelegramUserId = 4001,
            FirstName = "UserB", LastName = "Test"
        };
        _db.BotUsers.Add(user);
        _db.SaveChanges();
        return user;
    }

    private void SeedTenantB_Payment()
    {
        var user = SeedTenantB_User();
        var ev = SeedTenantB_Event();
        var registration = new Registration
        {
            BotInstanceId = _clientB, EventId = ev.Id,
            BotUserId = user.Id, ParticipantCount = 1,
            OriginalAmount = 200_000, FinalAmount = 200_000
        };
        _db.Registrations.Add(registration);

        var invoice = new Invoice
        {
            BotInstanceId = _clientB, RegistrationId = registration.Id,
            Status = InvoiceStatus.Active, OriginalAmount = 200_000,
            FinalAmount = 200_000, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };
        _db.Invoices.Add(invoice);
        registration.InvoiceId = invoice.Id;

        var payment = new Payment
        {
            BotInstanceId = _clientB, RegistrationId = registration.Id,
            InvoiceId = invoice.Id, Amount = 200_000,
            Status = PaymentStatus.ReceiptSubmitted
        };
        _db.Payments.Add(payment);

        var person = new Person
        {
            BotInstanceId = _clientB, FirstName = "UserB", LastName = "Test",
            PhoneNumberNormalized = "09129999999"
        };
        _db.Persons.Add(person);
        registration.Participants.Add(new RegistrationParticipant
        {
            PersonId = person.Id, Position = 0, IsMain = true
        });

        _db.SaveChanges();
    }

    private void SeedTenantB_EditRequest()
    {
        var user = SeedTenantB_User();
        var ev = SeedTenantB_Event();
        var registration = new Registration
        {
            BotInstanceId = _clientB, EventId = ev.Id,
            BotUserId = user.Id, ParticipantCount = 1
        };
        _db.Registrations.Add(registration);
        _db.RegistrationEditRequests.Add(new RegistrationEditRequest
        {
            BotInstanceId = _clientB, RegistrationId = registration.Id,
            RequestedByBotUserId = user.Id,
            Status = RegistrationEditRequestStatus.Pending
        });
        _db.SaveChanges();
    }

    private Discount SeedTenantB_Discount()
    {
        var discount = new Discount
        {
            BotInstanceId = _adminB, Code = "TENANTB_ONLY",
            DiscountType = DiscountValueType.FixedAmount, Value = 50_000,
            ScopeType = DiscountScopeType.Public,
            Applicability = DiscountApplicabilityType.AllEvents,
            IsActive = true
        };
        _db.Discounts.Add(discount);
        _db.SaveChanges();
        return discount;
    }

    private Domain.Entities.Event SeedTenantB_EventWithParticipants()
    {
        var ev = SeedTenantB_Event();
        var user = SeedTenantB_User();
        var registration = new Registration
        {
            BotInstanceId = _clientB, EventId = ev.Id,
            BotUserId = user.Id, ParticipantCount = 1,
            Status = RegistrationStatus.Confirmed
        };
        _db.Registrations.Add(registration);

        var person = new Person
        {
            BotInstanceId = _clientB, FirstName = "P1", LastName = "B",
            PhoneNumberNormalized = "09128888888"
        };
        _db.Persons.Add(person);
        registration.Participants.Add(new RegistrationParticipant
        {
            PersonId = person.Id, Position = 0, IsMain = true
        });

        _db.SaveChanges();
        return ev;
    }

    private Registration SeedTenantB_Registration()
    {
        var user = SeedTenantB_User();
        var ev = SeedTenantB_Event();
        var registration = new Registration
        {
            BotInstanceId = _clientB, EventId = ev.Id,
            BotUserId = user.Id, ParticipantCount = 1,
            OriginalAmount = 200_000, FinalAmount = 200_000,
            Status = RegistrationStatus.CollectCompanions
        };
        _db.Registrations.Add(registration);
        _db.SaveChanges();
        return registration;
    }

    private Registration SeedTenantB_RegistrationWithInvoice()
    {
        var reg = SeedTenantB_Registration();
        var invoice = new Invoice
        {
            BotInstanceId = _clientB, RegistrationId = reg.Id,
            Status = InvoiceStatus.Active, OriginalAmount = 200_000,
            FinalAmount = 200_000, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };
        _db.Invoices.Add(invoice);
        reg.InvoiceId = invoice.Id;
        _db.SaveChanges();
        return reg;
    }

    // ─── Helpers ────────────────────────────────────────────────────────────

    private static void SetupContext(ICurrentContext ctx, Guid botId, ActorType actorType, long telegramUserId)
    {
        ctx.BotInstanceId.Returns(botId);
        ctx.ActorType.Returns(actorType);
        ctx.ActorId.Returns(Guid.NewGuid().ToString());
        ctx.TelegramUserId.Returns(telegramUserId);
        ctx.IsPlatformScope.Returns(false);
    }

    public void Dispose() => _db.Dispose();

    // ─── Fakes ──────────────────────────────────────────────────────────────

    private sealed class FixedDateTime : IDateTime
    {
        public DateTimeOffset UtcNow => new(2026, 8, 27, 10, 0, 0, TimeSpan.Zero);
    }

    private sealed class FakeFeatureLimitService : IFeatureLimitService
    {
        public Task EnsureWithinLimitAsync(Guid botId, string key, long current, CancellationToken ct)
            => Task.CompletedTask;
        public Task<FeatureLimit> GetAsync(Guid botId, string key, CancellationToken ct)
            => Task.FromResult(new FeatureLimit(false, null));
    }
}
