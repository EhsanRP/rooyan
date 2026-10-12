using Microsoft.EntityFrameworkCore;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Events;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Single-field event edits (admin bot edit menu): each PATCH persists only its
/// own field, capacity can never drop below confirmed participants, and raising
/// capacity reopens an over-capacity-closed event with a notification.
/// </summary>
public sealed class UpdateEventTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _botId = Guid.NewGuid();
    private readonly ICurrentContext _ctx = Substitute.For<ICurrentContext>();
    private readonly IDateTime _clock = Substitute.For<IDateTime>();

    public UpdateEventTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        _ctx.BotInstanceId.Returns(_botId);
        _ctx.ActorType.Returns(ActorType.BotAdmin);
        _ctx.ActorId.Returns(Guid.NewGuid().ToString());
        _clock.UtcNow.Returns(DateTimeOffset.UtcNow);
    }

    [Theory]
    [InlineData("Name", "New name")]
    [InlineData("DescriptionText", "New description")]
    [InlineData("DateText", "1405/02/02")]
    [InlineData("TimeText", "20:00")]
    [InlineData("LocationText", "New hall")]
    public async Task SingleTextField_Persists_WithoutTouchingOthers(string field, string value)
    {
        var @event = NewEvent();
        _db.Events.Add(@event);
        await _db.SaveChangesAsync();

        var command = field switch
        {
            "Name" => new UpdateEventCommand(@event.Id) with { Name = value },
            "DescriptionText" => new UpdateEventCommand(@event.Id) with { DescriptionText = value },
            "DateText" => new UpdateEventCommand(@event.Id) with { DateText = value },
            "TimeText" => new UpdateEventCommand(@event.Id) with { TimeText = value },
            _ => new UpdateEventCommand(@event.Id) with { LocationText = value }
        };

        await new UpdateEventHandler(_db, _ctx, _clock).Handle(command, CancellationToken.None);

        var saved = await _db.Events.FirstAsync(e => e.Id == @event.Id);
        var actual = field switch
        {
            "Name" => saved.Name,
            "DescriptionText" => saved.DescriptionText,
            "DateText" => saved.DateText,
            "TimeText" => saved.TimeText,
            _ => saved.LocationText
        };
        Assert.Equal(value, actual);
        // Untouched fields keep their seed values.
        if (field != "Name") Assert.Equal("Orig", saved.Name);
        if (field != "PriceRial") Assert.Equal(100_000, saved.PriceRial);
    }

    [Fact]
    public async Task Price_Persists()
    {
        var @event = NewEvent();
        _db.Events.Add(@event);
        await _db.SaveChangesAsync();

        await new UpdateEventHandler(_db, _ctx, _clock)
            .Handle(new UpdateEventCommand(@event.Id) with { PriceRial = 250_000 }, CancellationToken.None);

        Assert.Equal(250_000, (await _db.Events.FirstAsync(e => e.Id == @event.Id)).PriceRial);
    }

    [Fact]
    public async Task CapacityBelowConfirmed_ThrowsConflict()
    {
        var @event = NewEvent(capacity: 10);
        _db.Events.Add(@event);
        await _db.SaveChangesAsync();
        await SeedConfirmedSlotsAsync(@event.Id, 4);

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            new UpdateEventHandler(_db, _ctx, _clock).Handle(
                new UpdateEventCommand(@event.Id) with { ChangeCapacity = true, Capacity = 2 },
                CancellationToken.None));

        Assert.Equal("CapacityBelowConfirmed", ex.Code);
    }

    [Fact]
    public async Task CapacityIncrease_ReopensClosedEvent_AndQueuesNotification()
    {
        var @event = NewEvent(capacity: 2);
        @event.OverCapacityClosed = true;
        _db.Events.Add(@event);
        await _db.SaveChangesAsync();

        await new UpdateEventHandler(_db, _ctx, _clock).Handle(
            new UpdateEventCommand(@event.Id) with { ChangeCapacity = true, Capacity = 10 },
            CancellationToken.None);

        var saved = await _db.Events.FirstAsync(e => e.Id == @event.Id);
        Assert.Equal(10, saved.Capacity);
        Assert.False(saved.OverCapacityClosed);
        Assert.Equal(1, await _db.Notifications.CountAsync(n =>
            n.NotificationKey == "EventCapacityIncreased" && n.RecipientId == @event.Id));
    }

    [Fact]
    public async Task CapacityValue_WithoutChangeCapacityFlag_IsIgnored()
    {
        var @event = NewEvent(capacity: 10);
        _db.Events.Add(@event);
        await _db.SaveChangesAsync();

        await new UpdateEventHandler(_db, _ctx, _clock).Handle(
            new UpdateEventCommand(@event.Id) with { Capacity = 3 },
            CancellationToken.None);

        Assert.Equal(10, (await _db.Events.FirstAsync(e => e.Id == @event.Id)).Capacity);
    }

    [Fact]
    public async Task TouchGuides_BumpsGuideVersion()
    {
        var @event = NewEvent();
        _db.Events.Add(@event);
        await _db.SaveChangesAsync();

        await new UpdateEventHandler(_db, _ctx, _clock).Handle(
            new UpdateEventCommand(@event.Id) with { TouchGuides = true }, CancellationToken.None);

        Assert.Equal(1, (await _db.Events.FirstAsync(e => e.Id == @event.Id)).GuideVersion);
    }

    private Domain.Entities.Event NewEvent(int capacity = 50) => new()
    {
        BotInstanceId = _botId,
        Name = "Orig",
        DescriptionText = "Desc",
        Capacity = capacity,
        IsUnlimitedCapacity = false,
        PriceRial = 100_000,
        DateText = "1405/01/01",
        TimeText = "18:00",
        LocationText = "Hall",
        Status = EventStatus.Active
    };

    private async Task SeedConfirmedSlotsAsync(Guid eventId, int slots)
    {
        var user = new BotUser { BotInstanceId = _botId, TelegramUserId = 999, FirstName = "A", LastName = "B" };
        _db.BotUsers.Add(user);
        var reg = new Registration
        {
            BotInstanceId = _botId, EventId = eventId, BotUserId = user.Id,
            ParticipantCount = slots, Status = RegistrationStatus.Confirmed
        };
        _db.Registrations.Add(reg);
        for (var i = 0; i < slots; i++)
        {
            var person = new Person
            {
                BotInstanceId = _botId, FirstName = $"F{i}", LastName = "L",
                PhoneNumberNormalized = $"0912000{i:000}"
            };
            _db.Persons.Add(person);
            reg.Participants.Add(new RegistrationParticipant
            {
                PersonId = person.Id, Position = i, IsMain = i == 0
            });
        }
        await _db.SaveChangesAsync();
    }

    public void Dispose() => _db.Dispose();
}
