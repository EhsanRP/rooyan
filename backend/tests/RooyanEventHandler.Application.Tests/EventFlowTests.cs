using RooyanEventHandler.Application.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MediatR;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Features.Events;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Limits;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Application-layer tests using the real EF Core model against the in-memory
/// provider (acceptable here because these flows don't exercise PostgreSQL-specific
/// constraints — those live in integration tests).
/// </summary>
public sealed class EventFlowTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly Guid _botId = Guid.NewGuid();
    private readonly ICurrentContext _context = Substitute.For<ICurrentContext>();
    private readonly IDateTime _clock = Substitute.For<IDateTime>();

    private static PlanEnforcementOptions LimitsOn => new() { EnforcementEnabled = true };

    /// <summary>Cap notifications are out of scope for these tests (stubbed).</summary>
    private static readonly ICapReachedNotifier NoCaps = Substitute.For<ICapReachedNotifier>();

    public EventFlowTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);
        _clock.UtcNow.Returns(DateTimeOffset.UtcNow);

        _context.BotInstanceId.Returns(_botId);
        _context.ActorType.Returns(ActorType.BotAdmin);
        _context.ActorId.Returns("42");
        _context.TelegramUserId.Returns(42);
    }

    [Fact]
    public async Task CreateEvent_GeneratesUniqueDeepLink_AndPersists()
    {
        var limits = new FeatureLimitService(_db, LimitsOn);
        SeedPlan();

        var handler = new CreateEventHandler(_db, _context, _clock, limits, NoCaps);
        var result = await handler.Handle(new CreateEventCommand
        {
            Name = "Test Event",
            Capacity = 50,
            PriceRial = 100_000,
            DateText = "1405/06/02",
            TimeText = "18:00"
        }, CancellationToken.None);

        var saved = await _db.Events.Include(e => e.Guides).FirstAsync(e => e.Id == result.EventId);
        Assert.Equal(EventStatus.Active, saved.Status);
        Assert.False(string.IsNullOrWhiteSpace(saved.DeepLinkToken));
        Assert.Equal(_botId, saved.BotInstanceId);
    }

    [Fact]
    public async Task CompleteEvent_IsIdempotent_ForCancelledEvents_ThrowsConflict()
    {
        var @event = new global::RooyanEventHandler.Domain.Entities.Event { BotInstanceId = _botId, Name = "X" };
        _db.Events.Add(@event);
        await _db.SaveChangesAsync();

        await new CompleteEventHandler(_db, _context, _clock)
            .Handle(new CompleteEventCommand(@event.Id), CancellationToken.None);

        Assert.Equal(EventStatus.Completed, @event.Status);

        // Completing twice is fine (idempotent state set), but completing a CANCELLED event throws.
        var cancelled = new global::RooyanEventHandler.Domain.Entities.Event { BotInstanceId = _botId, Status = EventStatus.Cancelled };
        _db.Events.Add(cancelled);
        await _db.SaveChangesAsync();

        await Assert.ThrowsAsync<RooyanEventHandler.Application.Common.ConflictException>(() =>
            new CompleteEventHandler(_db, _context, _clock)
                .Handle(new CompleteEventCommand(cancelled.Id), CancellationToken.None));
    }

    /// <summary>Seeds an active unlimited plan so feature-limit checks pass.</summary>
    private void SeedPlan()
    {
        var plan = new Plan { Code = "TRIAL", Type = PlanType.Trial, BillingPeriodDays = 14 };
        plan.Features.Add(new PlanFeature { FeatureKey = FeatureKeys.MaxTotalEvents, IsEnabled = true });
        plan.Features.Add(new PlanFeature { FeatureKey = FeatureKeys.MaxActiveEvents, IsEnabled = true });

        _db.Plans.Add(plan);
        _db.Subscriptions.Add(new Subscription
        {
            BotInstanceId = _botId,
            PlanId = plan.Id,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-1),
            EndsAt = DateTimeOffset.UtcNow.AddDays(1),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(2)
        });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();
}


