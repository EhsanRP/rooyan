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
/// Guide section CRUD: append order, 10-section cap, title/content edits,
/// soft-delete hiding, and guide-version bumps for bot cache refresh.
/// </summary>
public sealed class EventGuideTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _botId = Guid.NewGuid();
    private readonly ICurrentContext _ctx = Substitute.For<ICurrentContext>();
    private readonly IDateTime _clock = Substitute.For<IDateTime>();
    private readonly IFeatureLimitService _limits;

    private static PlanEnforcementOptions LimitsOn => new() { EnforcementEnabled = true };

    public EventGuideTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        _ctx.BotInstanceId.Returns(_botId);
        _ctx.ActorType.Returns(ActorType.BotAdmin);
        _ctx.ActorId.Returns(Guid.NewGuid().ToString());
        _clock.UtcNow.Returns(DateTimeOffset.UtcNow);
        _limits = new FeatureLimitService(_db, LimitsOn);
    }

    [Fact]
    public async Task Add_AppendsInOrder_AndBumpsVersion()
    {
        var @event = await NewEventAsync();

        var first = await new AddEventGuideHandler(_db, _ctx, _clock, _limits).Handle(
            new AddEventGuideCommand { EventId = @event.Id, Title = "A", ContentText = "a" },
            CancellationToken.None);
        var second = await new AddEventGuideHandler(_db, _ctx, _clock, _limits).Handle(
            new AddEventGuideCommand { EventId = @event.Id, Title = "B", ContentText = "b" },
            CancellationToken.None);

        var guides = await _db.EventGuides
            .Where(g => g.EventId == @event.Id && g.DeletedAt == null)
            .OrderBy(g => g.SortOrder)
            .ToListAsync();

        Assert.Equal([first.Id, second.Id], guides.Select(g => g.Id));
        Assert.Equal("A", guides[0].Title);
        Assert.Equal(2, (await _db.Events.FirstAsync(e => e.Id == @event.Id)).GuideVersion);
    }

    [Fact]
    public async Task Add_BeyondTen_ThrowsGuideLimitReached()
    {
        var @event = await NewEventAsync();
        for (var i = 0; i < 10; i++)
        {
            _db.EventGuides.Add(new EventGuide
            {
                BotInstanceId = _botId, EventId = @event.Id,
                Title = $"T{i}", ContentText = "x", SortOrder = i, IsActive = true
            });
        }
        await _db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            new AddEventGuideHandler(_db, _ctx, _clock, _limits).Handle(
                new AddEventGuideCommand { EventId = @event.Id, Title = "11th", ContentText = "x" },
                CancellationToken.None));

        Assert.Equal("GuideLimitReached", ex.Code);
    }

    [Fact]
    public async Task Update_EditsTitleAndContent_AndBumpsVersion()
    {
        var @event = await NewEventAsync();
        var guide = new EventGuide
        {
            BotInstanceId = _botId, EventId = @event.Id,
            Title = "Old", ContentText = "old", SortOrder = 0, IsActive = true
        };
        _db.EventGuides.Add(guide);
        await _db.SaveChangesAsync();

        await new UpdateEventGuideHandler(_db, _ctx, _clock, _limits).Handle(
            new UpdateEventGuideCommand { EventId = @event.Id, GuideId = guide.Id, Title = "New" },
            CancellationToken.None);
        await new UpdateEventGuideHandler(_db, _ctx, _clock, _limits).Handle(
            new UpdateEventGuideCommand { EventId = @event.Id, GuideId = guide.Id, ContentText = "new body" },
            CancellationToken.None);

        var saved = await _db.EventGuides.FirstAsync(g => g.Id == guide.Id);
        Assert.Equal("New", saved.Title);
        Assert.Equal("new body", saved.ContentText);
        Assert.Equal(2, (await _db.Events.FirstAsync(e => e.Id == @event.Id)).GuideVersion);
    }

    [Fact]
    public async Task Delete_HidesSection_AndBumpsVersion()
    {
        var @event = await NewEventAsync();
        var guide = new EventGuide
        {
            BotInstanceId = _botId, EventId = @event.Id,
            Title = "Gone", ContentText = "x", SortOrder = 0, IsActive = true
        };
        _db.EventGuides.Add(guide);
        await _db.SaveChangesAsync();

        await new DeleteEventGuideHandler(_db, _ctx, _clock, _limits).Handle(
            new DeleteEventGuideCommand(@event.Id, guide.Id), CancellationToken.None);

        var saved = await _db.EventGuides.IgnoreQueryFilters().FirstAsync(g => g.Id == guide.Id);
        Assert.NotNull(saved.DeletedAt);
        Assert.False(saved.IsActive);
        Assert.Equal(1, (await _db.Events.FirstAsync(e => e.Id == @event.Id)).GuideVersion);
    }

    private async Task<Domain.Entities.Event> NewEventAsync()
    {
        var @event = new Domain.Entities.Event
        {
            BotInstanceId = _botId, Name = "E",
            Capacity = 10, IsUnlimitedCapacity = false,
            PriceRial = 100_000, DateText = "1405/01/01", TimeText = "18:00",
            Status = EventStatus.Active
        };
        _db.Events.Add(@event);
        await _db.SaveChangesAsync();
        return @event;
    }

    public void Dispose() => _db.Dispose();
}
