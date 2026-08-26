using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Invoices;

/// <summary>
/// Cancels an invoice (user or admin action): releases its reservation and
/// cancels the registration (spec §9.1 Cancel at every step).
/// </summary>
public sealed record CancelInvoiceCommand : ICommand
{
    /// <summary>Invoice to cancel.</summary>
    public Guid InvoiceId { get; init; }
}

/// <summary>Executes the cancel + release chain idempotently.</summary>
public sealed class CancelInvoiceHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<CancelInvoiceCommand>
{
    /// <inheritdoc />
    public async Task Handle(CancelInvoiceCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        var invoice = await db.Invoices
            .FirstOrDefaultAsync(i => i.Id == request.InvoiceId && i.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(Invoice), request.InvoiceId);

        if (ctx.ActorType == ActorType.BotUser)
        {
            var owns = await db.Registrations
                .AnyAsync(r => r.Id == invoice.RegistrationId && r.BotUserId.ToString() == ctx.ActorId, ct);
            if (!owns)
            {
                throw new ForbiddenException("Invoice belongs to another user.");
            }
        }
        else
        {
            AdminGuard.EnsureBotAdmin(ctx);
        }

        // Idempotent: already-terminal invoices are a no-op.
        if (invoice.Status is InvoiceStatus.Cancelled or InvoiceStatus.Expired or InvoiceStatus.Paid)
        {
            return;
        }

        invoice.Status = InvoiceStatus.Cancelled;
        invoice.CancelledAt = now.UtcNow;

        var reservation = await db.Reservations
            .FirstOrDefaultAsync(r => r.InvoiceId == invoice.Id && r.Status == ReservationStatus.Active, ct);
        if (reservation is not null)
        {
            reservation.Status = ReservationStatus.Released;
            reservation.ReleasedAt = now.UtcNow;

            // Reopening a latched event when occupancy drops back under capacity.
            await TryReopenOverCapacityEventAsync(reservation.EventId, ct);
        }

        var registration = await db.Registrations.FirstAsync(r => r.Id == invoice.RegistrationId, ct);
        if (registration.Status is not (RegistrationStatus.Confirmed or RegistrationStatus.Rejected))
        {
            registration.Status = RegistrationStatus.Cancelled;
            registration.CancelledAt = now.UtcNow;
        }

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Invoice.Cancel", "Invoice", invoice.Id, success: true);

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// When capacity frees up below the configured limit on an over-capacity-closed
    /// event, reopen it and queue EventCapacityIncreased notifications (spec §8.1).
    /// </summary>
    private async Task TryReopenOverCapacityEventAsync(Guid eventId, CancellationToken ct)
    {
        var @event = await db.Events.FirstOrDefaultAsync(e => e.Id == eventId, ct);
        if (@event is null || !@event.OverCapacityClosed)
        {
            return;
        }

        var confirmed = await db.Registrations
            .Where(r => r.EventId == eventId && r.Status == RegistrationStatus.Confirmed)
            .SumAsync(r => (int?)r.ParticipantCount, ct) ?? 0;
        var reserved = await db.Reservations
            .Where(r => r.EventId == eventId && r.Status == ReservationStatus.Active)
            .SumAsync(r => (int?)r.ParticipantCount, ct) ?? 0;

        if (@event.IsUnlimitedCapacity || (@event.Capacity.HasValue && confirmed + reserved < @event.Capacity.Value))
        {
            @event.OverCapacityClosed = false;
            db.Notifications.Add(new Notification
            {
                BotInstanceId = @event.BotInstanceId,
                NotificationKey = "EventCapacityIncreased",
                RecipientScope = RecipientScopeType.EligibleUsers,
                RecipientId = @event.Id,
                PayloadJson = """{"Reason":"ReservationReleased"}""",
                ScheduledAt = now.UtcNow
            });
        }
    }
}
