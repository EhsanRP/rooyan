using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Events;

/// <summary>Marks an event completed — read-only for users afterwards.</summary>
public sealed record CompleteEventCommand(Guid EventId) : ICommand, IAdminRequest;

/// <summary>Handles event completion (spec §14 POST /api/events/{id}/complete).</summary>
public sealed class CompleteEventHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<CompleteEventCommand>
{
    /// <inheritdoc />
    public async Task Handle(CompleteEventCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.", new { ctx.ActorId, ctx.ActorType });
        AdminGuard.EnsureBotAdmin(ctx);

        var @event = await db.Events.FirstOrDefaultAsync(e => e.Id == request.EventId && e.BotInstanceId == botId, ct)
                     ?? throw new NotFoundException(nameof(Domain.Entities.Event), request.EventId, new
                     {
                         RequestEventId = request.EventId,
                         BotInstanceId = botId,
                         ActorId = ctx.ActorId,
                         ActorType = ctx.ActorType.ToString()
                     });

        if (@event.Status == EventStatus.Cancelled)
        {
            throw new ConflictException("EventCancelled", "A cancelled event cannot be completed.", new
            {
                EventId = request.EventId,
                CurrentStatus = @event.Status.ToString()
            });
        }

        @event.Status = EventStatus.Completed;

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Event.Complete", "Event", @event.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Cancels an event; confirmed participants are notified (spec §12 EventCancelled).</summary>
public sealed record CancelEventCommand(Guid EventId) : ICommand, IAdminRequest
{
    /// <summary>Optional admin-provided reason delivered to participants.</summary>
    public string? Reason { get; init; }
}

/// <summary>Handles event cancellation and queues participant notifications.</summary>
public sealed class CancelEventHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<CancelEventCommand>
{
    /// <inheritdoc />
    public async Task Handle(CancelEventCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.", new { ctx.ActorId, ctx.ActorType });
        AdminGuard.EnsureBotAdmin(ctx);

        var @event = await db.Events.FirstOrDefaultAsync(e => e.Id == request.EventId && e.BotInstanceId == botId, ct)
                     ?? throw new NotFoundException(nameof(Domain.Entities.Event), request.EventId, new
                     {
                         RequestEventId = request.EventId,
                         BotInstanceId = botId,
                         ActorId = ctx.ActorId,
                         ActorType = ctx.ActorType.ToString()
                     });

        if (@event.Status == EventStatus.Cancelled)
        {
            return; // Idempotent: cancelling twice is a no-op.
        }

        @event.Status = EventStatus.Cancelled;

        // Notify confirmed participants once.
        db.Notifications.Add(new Domain.Entities.Notification
        {
            BotInstanceId = botId,
            NotificationKey = "EventCancelled",
            RecipientScope = RecipientScopeType.EventConfirmedParticipants,
            RecipientId = @event.Id,
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                EventId = @event.Id,
                EventName = @event.Name,
                Reason = request.Reason ?? string.Empty
            }),
            ScheduledAt = now.UtcNow
        });

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Event.Cancel", "Event", @event.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}
