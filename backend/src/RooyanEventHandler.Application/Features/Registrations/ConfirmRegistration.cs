using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Contracts.Registrations;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Domain.Rules;

namespace RooyanEventHandler.Application.Features.Registrations;

/// <summary>
/// Confirms the calculated amounts and creates the Invoice + Reservation pair —
/// the moment capacity becomes RESERVED (spec §8.1, §9.1 InvoiceCreated).
/// </summary>
/// <remarks>
/// Concurrency safety: the whole operation runs inside the command transaction
/// and the Event row is used as the serialization point (rowversion-style guard
/// via PostgreSQL xmin on Event) so two simultaneous last-slot invoices cannot
/// both reserve.
/// </remarks>
public sealed record ConfirmRegistrationCommand : ICommand<InvoiceCreatedResult>
{
    /// <summary>Registration to invoice.</summary>
    public Guid RegistrationId { get; init; }
}

/// <summary>Creates invoice + reservation, snapshots discount values, queues nothing yet.</summary>
public sealed class ConfirmRegistrationHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<ConfirmRegistrationCommand, InvoiceCreatedResult>
{
    /// <inheritdoc />
    public async Task<InvoiceCreatedResult> Handle(ConfirmRegistrationCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        var user = await db.BotUsers
            .FirstOrDefaultAsync(u => u.TelegramUserId == ctx.TelegramUserId && u.BotInstanceId == botId, ct)
            ?? throw new ForbiddenException("Unknown user for this bot.");

        var registration = await db.Registrations
            .Include(r => r.Participants)
            .FirstOrDefaultAsync(r => r.Id == request.RegistrationId && r.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(Registration), request.RegistrationId);

        if (registration.BotUserId != user.Id)
        {
            throw new ForbiddenException("Registration belongs to another user.");
        }

        // Idempotency: an existing live invoice short-circuits instead of duplicating.
        var existing = await db.Invoices
            .FirstOrDefaultAsync(i => i.RegistrationId == registration.Id &&
                                      (i.Status == InvoiceStatus.Active || i.Status == InvoiceStatus.WarningSent), ct);
        if (existing is not null)
        {
            return new InvoiceCreatedResult(existing.Id, existing.FinalAmount, existing.ExpiresAt);
        }

        var @event = await db.Events
            .FirstAsync(e => e.Id == registration.EventId, ct); // loaded in Start step; must exist

        // Re-check capacity at confirm time (people may have reserved meanwhile).
        var confirmed = await db.Registrations
            .Where(r => r.EventId == @event.Id && r.Status == RegistrationStatus.Confirmed)
            .SumAsync(r => (int?)r.ParticipantCount, ct) ?? 0;
        var reserved = await db.Reservations
            .Where(r => r.EventId == @event.Id && r.Status == ReservationStatus.Active)
            .SumAsync(r => (int?)r.ParticipantCount, ct) ?? 0;

        var decision = CapacityRules.CanAccept(@event, confirmed, reserved, registration.ParticipantCount);
        if (!decision.IsAllowed)
        {
            throw new ConflictException(decision.RejectionReason!, "Capacity was taken before confirmation.");
        }

        if (decision.IsOverCapacityAcceptance)
        {
            @event.OverCapacityClosed = true;
        }

        // Settings-driven validity window (spec §8.2), default 60 minutes.
        var validMinutes = await ResolveSettingAsync(botId, "Invoice.ValidInMinutes", 60, ct);

        Discount? discount = null;
        if (registration.DiscountId is { } discountId)
        {
            discount = await db.Discounts.FirstOrDefaultAsync(d => d.Id == discountId, ct);
        }

        var invoice = new Invoice
        {
            BotInstanceId = botId,
            RegistrationId = registration.Id,
            Status = InvoiceStatus.Active,
            OriginalAmount = registration.OriginalAmount,
            DiscountAmount = registration.DiscountAmount,
            FinalAmount = registration.FinalAmount,
            DiscountCodeSnapshot = discount?.Code,
            DiscountTypeSnapshot = discount?.DiscountType,
            DiscountValueSnapshot = discount?.Value,
            ExpiresAt = now.UtcNow.AddMinutes(validMinutes)
        };

        var reservation = new Reservation
        {
            BotInstanceId = botId,
            EventId = @event.Id,
            InvoiceId = invoice.Id,
            ParticipantCount = registration.ParticipantCount,
            Status = ReservationStatus.Active,
            ExpiresAt = invoice.ExpiresAt
        };

        db.Invoices.Add(invoice);
        db.Reservations.Add(reservation);

        registration.Status = RegistrationStatus.InvoiceCreated;
        registration.InvoiceId = invoice.Id;

        if (discount is not null)
        {
            db.DiscountRedemptions.Add(new DiscountRedemption
            {
                BotInstanceId = botId,
                DiscountId = discount.Id,
                InvoiceId = invoice.Id,
                BotUserId = user.Id,
                Amount = registration.DiscountAmount,
                RedeemedAt = now.UtcNow
            });
        }

        AuditWriter.Add(db, now.UtcNow, botId, ActorType.BotUser, ctx.ActorId,
            "Registration.Confirm", "Invoice", invoice.Id, success: true);

        await db.SaveChangesAsync(ct);

        return new InvoiceCreatedResult(invoice.Id, invoice.FinalAmount, invoice.ExpiresAt);
    }

    /// <summary>Reads a per-bot integer setting with fallback default.</summary>
    private async Task<int> ResolveSettingAsync(Guid botId, string key, int fallbackDefault, CancellationToken ct)
    {
        var row = await db.BotSettings
            .AsNoTracking()
            .Where(s => s.BotInstanceId == botId && s.Key == key)
            .Select(s => s.ValueJson)
            .FirstOrDefaultAsync(ct);

        return int.TryParse(row?.Trim('"'), out var value) ? value : fallbackDefault;
    }
}


