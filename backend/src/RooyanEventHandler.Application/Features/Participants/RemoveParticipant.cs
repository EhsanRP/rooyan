using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Admin;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Domain.Rules;

namespace RooyanEventHandler.Application.Features.Participants;

/// <summary>
/// Removes a confirmed participant: requires confirmation + "was money refunded?"
/// step upstream; records a RefundRecord when refunded and FREES capacity
/// (owner decision, spec §27 item 5).
/// </summary>
public sealed record RemoveParticipantCommand : ICommand, IAdminRequest
{
    /// <summary>Registration the participant belongs to.</summary>
    public Guid RegistrationId { get; init; }

    /// <summary>Participant row to remove.</summary>
    public Guid RegistrationParticipantId { get; init; }

    /// <summary>True when the admin confirmed money was refunded externally.</summary>
    public bool MoneyRefunded { get; init; }

    /// <summary>Optional note stored on the refund record.</summary>
    public string? Note { get; init; }
}

/// <summary>Executes removal with refund bookkeeping and capacity reopening.</summary>
public sealed class RemoveParticipantHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<RemoveParticipantCommand>
{
    /// <inheritdoc />
    public async Task Handle(RemoveParticipantCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);
        var adminId = Guid.Parse(ctx.ActorId!);

        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        var participant = await db.RegistrationParticipants
            .Include(rp => rp.Registration)
            .Include(rp => rp.Person)
            .FirstOrDefaultAsync(rp => rp.Id == request.RegistrationParticipantId &&
                                       rp.RegistrationId == request.RegistrationId &&
                                       clientBotIds.Contains(rp.Registration.BotInstanceId), ct)
            ?? throw new NotFoundException(nameof(RegistrationParticipant), request.RegistrationParticipantId);

        var registration = participant.Registration;

        // Soft-remove the attendee line.
        participant.DeletedAt = now.UtcNow;

        var removedConfirmed = false;
        if (registration.Status == RegistrationStatus.Confirmed)
        {
            registration.ParticipantCount = Math.Max(0,
                registration.Participants.Count(p => p.DeletedAt == null));
            removedConfirmed = true;
        }

        // Refund bookkeeping (money movement is external/manual — spec §5.5).
        if (request.MoneyRefunded && removedConfirmed)
        {
            var invoice = registration.InvoiceId is { } iid
                ? await db.Invoices.AsNoTracking().FirstAsync(i => i.Id == iid, ct)
                : null;
            var payment = invoice is null
                ? null
                : await db.Payments.FirstOrDefaultAsync(p => p.InvoiceId == invoice.Id && p.Status == PaymentStatus.Approved, ct);

            if (payment is not null)
            {
                // Per-head refund basis: the event's per-person price.
                var @eventPrice = await db.Events.Where(e => e.Id == registration.EventId)
                    .Select(e => e.PriceRial).FirstAsync(ct);

                db.RefundRecords.Add(new RefundRecord
                {
                    BotInstanceId = botId,
                    PaymentId = payment.Id,
                    RegistrationParticipantId = participant.Id,
                    Amount = @eventPrice,
                    IsRefunded = true,
                    RecordedAt = now.UtcNow,
                    RecordedByAdminId = adminId,
                    Note = request.Note
                });
            }
        }

        // Freed slot returns to available capacity (spec §8.1 assumption confirmed).
        if (removedConfirmed)
        {
            var @event = await db.Events.FirstAsync(e => e.Id == registration.EventId, ct);
            if (@event.OverCapacityClosed)
            {
                var confirmed = await db.Registrations
                    .Where(r => r.EventId == @event.Id && r.Status == RegistrationStatus.Confirmed)
                    .SumAsync(r => (int?)r.ParticipantCount, ct) ?? 0;
                var reserved = await db.Reservations
                    .Where(r => r.EventId == @event.Id && r.Status == ReservationStatus.Active)
                    .SumAsync(r => (int?)r.ParticipantCount, ct) ?? 0;

                if (@event.IsUnlimitedCapacity ||
                    (@event.Capacity.HasValue && confirmed + reserved < @event.Capacity.Value))
                {
                    @event.OverCapacityClosed = false;
                    db.Notifications.Add(new Domain.Entities.Notification
                    {
                        BotInstanceId = botId,
                        NotificationKey = "EventCapacityIncreased",
                        RecipientScope = RecipientScopeType.EligibleUsers,
                        RecipientId = @event.Id,
                        PayloadJson = """{"Reason":"ParticipantRemoved"}""",
                        ScheduledAt = now.UtcNow
                    });
                }
            }
        }

        AuditWriter.Add(db, now.UtcNow, botId, ActorType.BotAdmin, ctx.ActorId,
            "Participant.Remove", "RegistrationParticipant", participant.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}
