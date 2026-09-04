using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Payments;

/// <summary>
/// Records one receipt submission — a single photo or a whole media album as ONE
/// batch attached to the invoice's payment row (spec §11.2 step 7).
/// The client bot groups the album and posts file ids together.
/// </summary>
public sealed record SubmitReceiptCommand : ICommand<SubmitReceiptResult>
{
    /// <summary>Invoiced registration.</summary>
    public Guid RegistrationId { get; init; }

    /// <summary>Telegram media_group_id when this is an album.</summary>
    public string? MediaGroupId { get; init; }

    /// <summary>Files of the batch in arrival order.</summary>
    public List<ReceiptFileInput> Files { get; init; } = [];
}

/// <summary>One receipt file descriptor.</summary>
public sealed record ReceiptFileInput(
    string TelegramFileId,
    string MimeType,
    long SizeBytes,
    byte[]? FileContent = null);

/// <summary>Acknowledgement with payment state.</summary>
public sealed record SubmitReceiptResult(Guid PaymentId, PaymentStatus Status);

/// <summary>
/// Creates/attaches to the Payment (1:1 per invoice), stores the submission
/// batch, notifies all bot admins (spec §12 PaymentReview) and acknowledges the user.
/// </summary>
public sealed class SubmitReceiptHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    ITelegramFileSender telegramSender,
    ILogger<SubmitReceiptHandler> logger) : IRequestHandler<SubmitReceiptCommand, SubmitReceiptResult>
{
    /// <inheritdoc />
    public async Task<SubmitReceiptResult> Handle(SubmitReceiptCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        if (request.Files.Count == 0)
        {
            throw new BusinessRuleException("NoFiles", "At least one receipt file is required.");
        }

        var user = await db.BotUsers
            .FirstOrDefaultAsync(u => u.TelegramUserId == ctx.TelegramUserId && u.BotInstanceId == botId, ct)
            ?? throw new ForbiddenException("Unknown user for this bot.");

        var registration = await db.Registrations
            .FirstOrDefaultAsync(r => r.Id == request.RegistrationId && r.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(Registration), request.RegistrationId);

        if (registration.InvoiceId is not { } invoiceId)
        {
            throw new ConflictException("NoInvoice", "Confirm the registration before submitting a receipt.");
        }

        var invoice = await db.Invoices.FirstAsync(i => i.Id == invoiceId, ct);

        if (invoice.Status is InvoiceStatus.Expired or InvoiceStatus.Cancelled)
        {
            throw new ConflictException("InvoiceClosed", "This invoice is closed; start the registration again.");
        }

        // 1:1 payment per invoice — create lazily on first submission.
        var payment = await db.Payments.FirstOrDefaultAsync(p => p.InvoiceId == invoiceId, ct);
        if (payment is null)
        {
            payment = new Payment
            {
                BotInstanceId = botId,
                RegistrationId = registration.Id,
                InvoiceId = invoiceId,
                Amount = invoice.FinalAmount,
                Status = PaymentStatus.AwaitingReceipt
            };
            db.Payments.Add(payment);
        }

        if (payment.Status is PaymentStatus.Approved or PaymentStatus.Rejected)
        {
            throw new ConflictException("AlreadyReviewed", "Payment was already reviewed by an admin.");
        }

        var submission = new PaymentReceiptSubmission
        {
            BotInstanceId = botId,
            PaymentId = payment.Id,
            TelegramMediaGroupId = request.MediaGroupId,
            SubmittedByBotUserId = user.Id,
            SubmittedAt = now.UtcNow,
            Status = ReceiptSubmissionStatus.Received
        };

        // Process files: client bot provides ClientFileId and FileContent
        // We'll also forward to admin bot to get AdminFileId.
        // BotAdmins live under the ADMIN bot, and the link is stored on the
        // client bot row (ClientBot.AdminBotInstanceId -> admin bot Id).
        var receiptFiles = new List<PaymentReceiptFile>();

        var adminBotId = await db.BotInstances
            .Where(b => b.Id == botId && b.AdminBotInstanceId != null)
            .Select(b => b.AdminBotInstanceId!.Value)
            .FirstOrDefaultAsync(ct);

        // All active admin chats: the forward is tried on each in order until
        // one succeeds. The first row is not guaranteed to have ever started
        // the admin bot ("chat not found"), so single-target sends fail while
        // another admin would work.
        var adminChatIds = adminBotId != Guid.Empty
            ? await db.BotAdmins
                .Where(a => a.BotInstanceId == adminBotId && a.IsActive && a.TelegramUserId != 0)
                .Select(a => a.TelegramUserId)
                .ToListAsync(ct)
            : [];

        if (adminBotId == Guid.Empty)
        {
            logger.LogWarning("Receipt forwarding skipped: client bot {BotId} has no linked admin bot", botId);
        }
        else if (adminChatIds.Count == 0)
        {
            logger.LogWarning("Receipt forwarding skipped: no active admin found under admin bot {AdminBotId}", adminBotId);
        }

        for (int i = 0; i < request.Files.Count; i++)
        {
            var f = request.Files[i];
            string? adminFileId = null;

            // If we have file content, forward to admin bot to get its file_id
            if (f.FileContent == null || f.FileContent.Length == 0)
            {
                logger.LogWarning("Receipt file {Index} has no FileContent; AdminFileId will stay null", i);
            }
            else if (adminChatIds.Count > 0 && adminBotId != Guid.Empty)
            {
                foreach (var adminChatId in adminChatIds)
                {
                    try
                    {
                        // Send photo to an active admin's chat to get admin bot's file_id
                        adminFileId = await telegramSender.SendPhotoAsync(
                            adminBotId,
                            f.FileContent,
                            adminChatId,
                            ct);
                        if (adminFileId is not null)
                        {
                            break;
                        }
                        logger.LogDebug("Admin-bot photo forward to {ChatId} returned null; trying next admin", adminChatId);
                    }
                    catch (Exception ex)
                    {
                        // Log but don't fail the submission
                        // The file will still have ClientFileId
                        logger.LogDebug(ex, "Admin-bot photo forward to {ChatId} failed; trying next admin", adminChatId);
                    }
                }
                if (adminFileId is null)
                {
                    logger.LogWarning("Admin-bot photo forward failed for all {Count} admins; AdminFileId will stay null", adminChatIds.Count);
                }
            }

            receiptFiles.Add(new PaymentReceiptFile
            {
                SubmissionId = submission.Id,
                ClientFileId = f.TelegramFileId, // This comes from client bot
                AdminFileId = adminFileId, // This is set when admin bot receives the photo
                MimeType = f.MimeType,
                SizeBytes = f.SizeBytes,
                FileContent = f.FileContent,
                SortOrder = i
            });
        }

        submission.Files = receiptFiles;

        db.ReceiptSubmissions.Add(submission);

        // State transitions: invoice → ReceiptSubmitted chain.
        payment.Status = PaymentStatus.ReceiptSubmitted;
        payment.SubmittedAt = now.UtcNow;
        registration.Status = RegistrationStatus.ReceiptSubmitted;

        // Notify ALL active admins (spec §12: PaymentReview audience).
        // Resolve admin bot ID — BotAdmins are stored under the admin bot, not the client bot.
        // (adminBotId was already resolved above for the photo forwarding.)
        var notifyBotId = adminBotId != Guid.Empty ? adminBotId : botId;

        db.Notifications.Add(new Notification
        {
            BotInstanceId = notifyBotId,
            NotificationKey = "PaymentReview",
            RecipientScope = RecipientScopeType.AllAdmins,
            RecipientId = null,
            PayloadJson = JsonSerializer.Serialize(new
            {
                PaymentId = payment.Id,
                RegistrationId = registration.Id,
                EventId = registration.EventId,
                Amount = invoice.FinalAmount,
                UserTelegramUserId = user.TelegramUserId,
                UserName = $"{user.FirstName} {user.LastName}".Trim()
            }),
            ScheduledAt = now.UtcNow
        });

        AuditWriter.Add(db, now.UtcNow, botId, ActorType.BotUser, ctx.ActorId,
            "Payment.SubmitReceipt", "Payment", payment.Id, success: true);

        await db.SaveChangesAsync(ct);

        return new SubmitReceiptResult(payment.Id, payment.Status);
    }
}