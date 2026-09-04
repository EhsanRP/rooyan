using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;

namespace RooyanEventHandler.Application.Features.Events;

/// <summary>Soft-deletes an event WITHOUT notifying users (admin "delete" menu).</summary>
/// <remarks>
/// Unlike <see cref="CancelEventCommand"/> (which marks the event Cancelled and
/// queues an EventCancelled notification to confirmed participants), deletion is
/// silent: the row is only stamped with DeletedAt via the central soft-delete
/// pipeline in AppDbContext, and the global query filter hides it everywhere.
/// Idempotent: deleting an already-deleted event is a no-op.
/// </remarks>
public sealed record DeleteEventCommand(Guid EventId) : ICommand, IAdminRequest;

/// <summary>Handles silent soft-deletion of an event (spec §14 DELETE /api/events/{id}).</summary>
public sealed class DeleteEventHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<DeleteEventCommand>
{
    /// <inheritdoc />
    public async Task Handle(DeleteEventCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        // The global query filter already excludes soft-deleted rows, so a
        // second delete of the same event simply finds nothing → no-op.
        var @event = await db.Events
            .FirstOrDefaultAsync(e => e.Id == request.EventId && e.BotInstanceId == botId, ct);
        if (@event is null)
        {
            return;
        }

        // Physical Remove() is intercepted by AppDbContext.SaveChangesAsync and
        // converted into a DeletedAt update — no data is ever lost.
        db.Events.Remove(@event);

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Event.Delete", "Event", @event.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}
