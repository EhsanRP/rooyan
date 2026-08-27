using Microsoft.EntityFrameworkCore;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Features.Admin;
using RooyanEventHandler.Application.Features.Public;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Covers every admin/public query added for the bot panels:
/// pending payments, pending edit requests, event participants paging,
/// the /api/admin/me probe, and public contact/channel/method listings.
/// </summary>
public sealed class AdminAndPublicQueriesTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _botId = Guid.NewGuid();
    private readonly Guid _clientBotId = Guid.NewGuid();
    private readonly ICurrentContext _ctx = Substitute.For<ICurrentContext>();

    public AdminAndPublicQueriesTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        _ctx.BotInstanceId.Returns(_botId);
        _ctx.ActorType.Returns(ActorType.BotAdmin);
        _ctx.ActorId.Returns("42");
        _ctx.TelegramUserId.Returns(42);
        _ctx.IsPlatformScope.Returns(false);

        // Seed a client bot linked to _botId (admin bot) so queries via AdminBotInstanceId work.
        _db.BotInstances.Add(new BotInstance
        {
            Id = _clientBotId,
            AdminBotInstanceId = _botId,
            BotUsername = "test_client_bot",
            Status = BotInstanceStatus.Active
        });
        _db.BotInstances.Add(new BotInstance
        {
            Id = _botId,
            BotUsername = "test_admin_bot",
            Status = BotInstanceStatus.Active
        });
    }

    [Fact]
    public async Task PendingPayments_ReturnsOnlySubmitted_WithPayerAndEvent()
    {
        var user = NewUser("Sara", "Ahmadi");
        var @event = NewEvent("Trip");
        var registration = NewRegistration(user, @event);

        var approved = NewPayment(registration, PaymentStatus.Approved);
        var submitted = NewPayment(registration, PaymentStatus.ReceiptSubmitted);

        _db.BotUsers.Add(user);
        _db.Events.Add(@event);
        _db.Registrations.Add(registration);
        _db.Payments.AddRange(approved, submitted);
        await _db.SaveChangesAsync();

        var result = await new ListPendingPaymentsHandler(_db, _ctx)
            .Handle(new ListPendingPaymentsQuery(), CancellationToken.None);

        var payment = Assert.Single(result);
        Assert.Equal(submitted.Id, payment.PaymentId);
        Assert.Equal("Trip", payment.EventName);
        Assert.Equal(user.TelegramUserId, payment.PayerTelegramUserId);
    }

    [Fact]
    public async Task PendingEdits_ReturnsOnlyPendingRequests()
    {
        var user = NewUser("Ali", "Rezaei");
        var registration = new Registration
        {
            BotInstanceId = _clientBotId, EventId = Guid.NewGuid(),
            BotUserId = user.Id, ParticipantCount = 1
        };

        _db.BotUsers.Add(user);
        _db.Registrations.Add(registration);
        _db.RegistrationEditRequests.AddRange(
            new RegistrationEditRequest
            {
                BotInstanceId = _clientBotId, RegistrationId = registration.Id,
                RequestedByBotUserId = user.Id,
                Status = RegistrationEditRequestStatus.Pending
            },
            new RegistrationEditRequest
            {
                BotInstanceId = _clientBotId, RegistrationId = registration.Id,
                RequestedByBotUserId = user.Id,
                Status = RegistrationEditRequestStatus.Approved
            });
        await _db.SaveChangesAsync();

        var result = await new ListPendingEditRequestsHandler(_db, _ctx)
            .Handle(new ListPendingEditRequestsQuery(), CancellationToken.None);

        var request = Assert.Single(result);
        Assert.Equal(user.TelegramUserId, request.RequesterTelegramUserId);
        Assert.Contains("Ali", request.RequesterName);
    }

    [Fact]
    public async Task EventParticipants_Paginates_AndMarksMainRows()
    {
        var @event = NewEvent("Concert");

        for (var i = 0; i < 2; i++)
        {
            var user = NewUser($"U{i}", "Test");
            var reg = new Registration
            {
                BotInstanceId = _clientBotId, EventId = @event.Id,
                BotUserId = user.Id, ParticipantCount = 2,
                Status = RegistrationStatus.Confirmed
            };

            foreach (var position in Enumerable.Range(0, 2))
            {
                var person = new Person
                {
                    BotInstanceId = _clientBotId,
                    FirstName = $"F{i}{position}",
                    LastName = "L",
                    PhoneNumberNormalized = $"09120000{i}{position}"
                };
                _db.Persons.Add(person);
                reg.Participants.Add(new RegistrationParticipant
                {
                    PersonId = person.Id,
                    Position = position,
                    IsMain = position == 0
                });
            }

            _db.BotUsers.Add(user);
            _db.Registrations.Add(reg);
        }

        _db.Events.Add(@event);
        await _db.SaveChangesAsync();

        var page1 = await new ListEventParticipantsHandler(_db, _ctx)
            .Handle(new ListEventParticipantsQuery { EventId = @event.Id, Page = 1, PageSize = 3 },
                CancellationToken.None);

        Assert.Equal(4, page1.TotalCount);  // 2 registrations × 2 people
        Assert.Equal(3, page1.Items.Count); // page size respected
        Assert.Contains(page1.Items, p => p.IsMain);

        var page2 = await new ListEventParticipantsHandler(_db, _ctx)
            .Handle(new ListEventParticipantsQuery { EventId = @event.Id, Page = 2, PageSize = 3 },
                CancellationToken.None);
        Assert.Single(page2.Items);
    }

    [Fact]
    public async Task AdminMe_True_ForVerifiedAdmin_False_Otherwise()
    {
        _db.BotAdmins.Add(new BotAdmin
        {
            BotInstanceId = _botId, TelegramUserId = 777,
            Username = "boss", Role = BotAdminRole.SuperAdmin, IsActive = true
        });
        await _db.SaveChangesAsync();

        // Verified admin actor.
        _ctx.ActorType.Returns(ActorType.BotAdmin);
        _ctx.TelegramUserId.Returns(777);
        var me = await new GetAdminMeHandler(_db, _ctx).Handle(new GetAdminMeQuery(), CancellationToken.None);
        Assert.True(me.IsAdmin);
        Assert.Equal("SuperAdmin", me.Role);

        // Non-admin actor.
        _ctx.ActorType.Returns(ActorType.BotUser);
        _ctx.TelegramUserId.Returns(12345);
        var stranger = await new GetAdminMeHandler(_db, _ctx)
            .Handle(new GetAdminMeQuery(), CancellationToken.None);
        Assert.False(stranger.IsAdmin);
    }

    [Fact]
    public async Task PublicInfo_ReturnsActiveOnly()
    {
        _db.ContactMethods.Add(new ContactMethod
        {
            BotInstanceId = _botId, Type = ContactMethodType.Telegram,
            Value = "@support", SortOrder = 0, IsActive = true
        });
        _db.ContactMethods.Add(new ContactMethod
        {
            BotInstanceId = _botId, Type = ContactMethodType.Phone,
            Value = "", SortOrder = 1, IsActive = true // empty → hidden per spec §5.2
        });
        _db.Channels.Add(new Channel
        {
            BotInstanceId = _botId, Title = "News",
            TelegramUrl = "https://t.me/news", SortOrder = 0,
            IsActive = false // inactive → hidden
        });
        _db.PaymentMethods.Add(new PaymentMethod
        {
            BotInstanceId = _botId, Title = "Mellat", BankName = "Mellat",
            CardNumber = "6100000000000000", IsDefault = true, IsActive = true
        });
        _db.PaymentMethods.Add(new PaymentMethod
        {
            BotInstanceId = _botId, Title = "Old", BankName = "X",
            CardNumber = "1", IsActive = false
        });
        await _db.SaveChangesAsync();

        var contacts = await new ListContactMethodsHandler(_db, _ctx)
            .Handle(new ListContactMethodsQuery(), CancellationToken.None);
        var channels = await new ListChannelsHandler(_db, _ctx)
            .Handle(new ListChannelsQuery(), CancellationToken.None);
        var methods = await new ListActivePaymentMethodsHandler(_db, _ctx)
            .Handle(new ListActivePaymentMethodsQuery(), CancellationToken.None);

        var contact = Assert.Single(contacts);
        Assert.Equal("@support", contact.Value);
        Assert.Empty(channels);
        var method = Assert.Single(methods);
        Assert.True(method.IsDefault);
    }

    // ---- Helpers -----------------------------------------------------------------

    private BotUser NewUser(string first, string last) => new()
    {
        BotInstanceId = _clientBotId,
        TelegramUserId = Random.Shared.Next(1000, 999999),
        FirstName = first, LastName = last
    };

    private Domain.Entities.Event NewEvent(string name) => new()
    {
        BotInstanceId = _clientBotId, Name = name,
        Capacity = 100, IsUnlimitedCapacity = false
    };

    private Registration NewRegistration(BotUser user, Domain.Entities.Event @event) => new()
    {
        BotInstanceId = _clientBotId, EventId = @event.Id,
        BotUserId = user.Id, ParticipantCount = 1
    };

    private Payment NewPayment(Registration registration, PaymentStatus status) => new()
    {
        BotInstanceId = _clientBotId, RegistrationId = registration.Id,
        InvoiceId = Guid.NewGuid(), Amount = 500_000, Status = status
    };

    public void Dispose() => _db.Dispose();
}
