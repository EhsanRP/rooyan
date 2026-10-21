using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Admin;
using RooyanEventHandler.Application.Features.Events;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Payments;

/// <summary>Admin approves a payment; atomically confirms reservation + registration (spec §14).</summary>
public sealed record ApprovePaymentCommand : ICommand<PaymentReviewResult>, IAdminRequest
{
    /// <summary>Payment to approve.</summary>
    public Guid PaymentId { get; init; }
}

/// <summary>Rejects a payment; reason is mandatory and delivered to the user (spec §11.2 step 10).</summary>
public sealed record RejectPaymentCommand : ICommand<PaymentReviewResult>, IAdminRequest
{
    /// <summary>Payment to reject.</summary>
    public Guid PaymentId { get; init; }

    /// <summary>Reason shown/delivered to the user.</summary>
    public string Reason { get; init; } = string.Empty;
}

/// <summary>Result of an approve/reject review.</summary>
public sealed record PaymentReviewResult(Guid PaymentId, PaymentStatus Status);

/// <summary>
/// Shared implementation of the two review transitions. Idempotency: both only
/// act from <see cref="PaymentStatus.ReceiptSubmitted"/>; repeated calls return
/// the current state instead of failing (spec §23).
/// </summary>
public sealed class PaymentReviewHandlers(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    IFeatureLimitService features,
    ICapReachedNotifier caps) :
    IRequestHandler<ApprovePaymentCommand, PaymentReviewResult>,
    IRequestHandler<RejectPaymentCommand, PaymentReviewResult>
{
    /// <inheritdoc />
    public async Task<PaymentReviewResult> Handle(ApprovePaymentCommand request, CancellationToken ct)
        => await ReviewAsync(request.PaymentId, approve: true, reason: null, ct);

    /// <inheritdoc />
    public async Task<PaymentReviewResult> Handle(RejectPaymentCommand request, CancellationToken ct)
        => await ReviewAsync(request.PaymentId, approve: false, request.Reason, ct);

    /// <summary>Executes the guarded transition with all side effects in one transaction.</summary>
    private async Task<PaymentReviewResult> ReviewAsync(Guid paymentId, bool approve, string? reason, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        // Expiry = the customer reviews no more receipts (participants of
        // ongoing events keep registering — see StartRegistration).
        await features.EnsureBotWritableAsync(botId, ct);

        var adminId = Guid.Parse(ctx.ActorId!);

        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        var payment = await db.Payments
            .Include(p => p.Submissions)
            .FirstOrDefaultAsync(p => p.Id == paymentId && clientBotIds.Contains(p.BotInstanceId), ct)
            ?? throw new NotFoundException(nameof(Payment), paymentId);

        // Idempotent short-circuit for already-reviewed payments.
        if (payment.Status is PaymentStatus.Approved or PaymentStatus.Rejected)
        {
            AuditWriter.Add(db, now.UtcNow, botId, ActorType.BotAdmin, ctx.ActorId,
                approve ? "Payment.Approve" : "Payment.Reject",
                "Payment", payment.Id, success: false,
                failureReason: "AlreadyReviewed", metadata: new { RequestedState = approve });
            await db.SaveChangesAsync(ct);
            return new PaymentReviewResult(payment.Id, payment.Status);
        }

        if (payment.Status != PaymentStatus.ReceiptSubmitted)
        {
            throw new ConflictException("InvalidState", "Only submitted receipts can be reviewed.");
        }

        var registration = await db.Registrations.FirstAsync(r => r.Id == payment.RegistrationId, ct);
        var targetUser = await db.BotUsers.AsNoTracking().FirstAsync(u => u.Id == registration.BotUserId, ct);
        var invoice = await db.Invoices.FirstAsync(i => i.Id == payment.InvoiceId, ct);
        var reservation = await db.Reservations
            .FirstOrDefaultAsync(r => r.InvoiceId == invoice.Id && r.Status == ReservationStatus.Active, ct);

        if (approve)
        {
            payment.Status = PaymentStatus.Approved;
            payment.ApprovedAt = now.UtcNow;
            payment.ReviewedByAdminId = adminId;

            invoice.Status = InvoiceStatus.Paid;
            registration.Status = RegistrationStatus.Confirmed;

            if (reservation is not null)
            {
                reservation.Status = ReservationStatus.Confirmed;
                reservation.ConfirmedAt = now.UtcNow;
            }

            NotifyUser("RegistrationConfirmed", new
            {
                EventId = registration.EventId,
                Amount = invoice.FinalAmount.ToString()
            }, payment.BotInstanceId);

            AuditWriter.Add(db, now.UtcNow, botId, ActorType.BotAdmin, ctx.ActorId,
                "Payment.Approve", "Payment", payment.Id, success: true);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new BusinessRuleException("ReasonRequired", "A rejection reason is required.");
            }

            payment.Status = PaymentStatus.Rejected;
            payment.RejectedAt = now.UtcNow;
            payment.RejectionReason = reason;
            payment.ReviewedByAdminId = adminId;

            invoice.Status = InvoiceStatus.Cancelled;
            invoice.CancelledAt = now.UtcNow;
            registration.Status = RegistrationStatus.Rejected; // user may restart

            if (reservation is not null)
            {
                reservation.Status = ReservationStatus.Released;
                reservation.ReleasedAt = now.UtcNow;
            }

            NotifyUser("PaymentRejected", new
            {
                Reason = reason
            }, payment.BotInstanceId);

            AuditWriter.Add(db, now.UtcNow, botId, ActorType.BotAdmin, ctx.ActorId,
                "Payment.Reject", "Payment", payment.Id, success: true);
        }

        foreach (var submission in payment.Submissions.Where(s => s.Status == ReceiptSubmissionStatus.Received))
        {
            submission.Status = ReceiptSubmissionStatus.Processed;
        }

        await db.SaveChangesAsync(ct);

        // G3: the registration just became CONFIRMED — participant usage strictly
        // rises here (the unpaid start only checks coming capacity). Notify the
        // exact cap boundaries best-effort on the same tenant notions the gates
        // in StartRegistration use (payment's tenant).
        if (approve)
        {
            await NotifyParticipantCapBoundariesAsync(payment.BotInstanceId, registration, ct);
        }

        return new PaymentReviewResult(payment.Id, payment.Status);

        // Local helper building a User-scope notification row for the payer.
        // NOTE: tenant must be the CLIENT bot (payment.BotInstanceId) — the user
        // only chats with the client bot, so the delivery worker must send with
        // the client bot's token. Sending via the admin bot yields Telegram 403.
        void NotifyUser(string key, object payload, Guid tenant)
        {
            db.Notifications.Add(new Notification
            {
                BotInstanceId = tenant,
                NotificationKey = key,
                RecipientScope = RecipientScopeType.User,
                RecipientId = targetUser.Id,
                PayloadJson = JsonSerializer.Serialize(payload),
                ScheduledAt = now.UtcNow
            });
        }
    }

    /// <summary>
    /// G3/G5: after a successful confirmation, queue the cap-reached fan-out when
    /// the confirmed usage EXACTLY equals the effective cap. Payment receipts are
    /// client-bot rows while the SUBSCRIPTION (and its caps) anchors to the ADMIN
    /// bot (see AdjustSubscriptionQuotaHandler/BotGroups), so resolve the admin bot
    /// for cap resolution and count usage across the whole tenant (admin + its
    /// client bots). Master-switch independent by owner decision; best-effort —
    /// never breaks the approval transaction.
    /// </summary>
    private async Task NotifyParticipantCapBoundariesAsync(Guid clientBotId, Registration registration, CancellationToken ct)
    {
        var clientBot = await db.BotInstances.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == clientBotId, ct);
        var adminBotId = clientBot?.AdminBotInstanceId ?? clientBotId;

        var tenantBotIds = await db.BotInstances
            .Where(b => b.Id == adminBotId || b.AdminBotInstanceId == adminBotId)
            .Select(b => b.Id)
            .ToListAsync(ct);

        var periodStart = await features.GetCurrentPeriodStartAsync(adminBotId, ct);
        if (periodStart is not null)
        {
            var periodSlots = await db.Registrations
                .Where(r => tenantBotIds.Contains(r.BotInstanceId) &&
                            r.Status == RegistrationStatus.Confirmed &&
                            r.CreatedAt >= periodStart.Value)
                .SumAsync(r => (int?)r.ParticipantCount, ct) ?? 0;
            await caps.NotifyIfReachedAsync(adminBotId, FeatureKeys.MaxTotalParticipants, periodSlots, ct);
        }

        var eventSlots = await db.RegistrationParticipants
            .Where(rp => rp.Registration.EventId == registration.EventId &&
                         rp.Registration.Status == RegistrationStatus.Confirmed &&
                         rp.DeletedAt == null)
            .CountAsync(ct);
        await caps.NotifyIfReachedAsync(adminBotId, FeatureKeys.MaxParticipantsPerEvent, eventSlots, ct);
    }
}

