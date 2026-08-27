using RooyanEventHandler.Contracts.Admin;
using System.Text.Json;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Admin;
using RooyanEventHandler.Application.Features.Events;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Broadcasts;

/// <summary>Preview payload: message plus recipient count before queueing (spec §11.4 steps 2–3).</summary>
public sealed record PreviewBroadcastCommand : IQuery<BroadcastPreviewResult>, IAdminRequest
{
    /// <summary>Audience type.</summary>
    public BroadcastType Type { get; init; }

    /// <summary>Event id for EventParticipants broadcasts.</summary>
    public Guid? EventId { get; init; }

    /// <summary>Message text.</summary>
    public string Text { get; init; } = string.Empty;
}

/// <summary>Queues a broadcast after preview confirmation (spec §11.4 step 5).</summary>
public sealed record QueueBroadcastCommand : ICommand<BroadcastStatusDto>, IAdminRequest
{
    /// <summary>Audience type.</summary>
    public BroadcastType Type { get; init; }

    /// <summary>Event id for EventParticipants broadcasts.</summary>
    public Guid? EventId { get; init; }

    /// <summary>Message text.</summary>
    public string Text { get; init; } = string.Empty;
}

/// <summary>Validates broadcast payloads against plan capabilities (spec §17).</summary>
public sealed class BroadcastValidator : AbstractValidator<QueueBroadcastCommand>
{
    /// <summary>Builds the rule set.</summary>
    public BroadcastValidator()
    {
        RuleFor(x => x.Text).NotEmpty().MaximumLength(4000);
        RuleFor(x => x.EventId).NotNull()
            .When(x => x.Type == BroadcastType.EventParticipants)
            .WithMessage("EventId is required for event-participant broadcasts.");
        RuleFor(x => x.EventId).Null()
            .When(x => x.Type == BroadcastType.AllUsers);
    }
}

/// <summary>Implements preview + queue: resolves audiences, enforces plan caps, snapshots recipients.</summary>
public sealed class BroadcastHandlers(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    IFeatureLimitService features) :
    IRequestHandler<PreviewBroadcastCommand, BroadcastPreviewResult>,
    IRequestHandler<QueueBroadcastCommand, BroadcastStatusDto>
{
    /// <inheritdoc />
    public async Task<BroadcastPreviewResult> Handle(PreviewBroadcastCommand request, CancellationToken ct)
    {
        var recipients = await ResolveRecipientsAsync(request.Type, request.EventId, ct);
        return new BroadcastPreviewResult(recipients.Count, request.Text);
    }

    /// <inheritdoc />
    public async Task<BroadcastStatusDto> Handle(QueueBroadcastCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var recipients = await ResolveRecipientsAsync(request.Type, request.EventId, ct);

        // Plan capability LOCKS (spec §17, owner decision): a limitation only
        // restricts while it is ENABLED in the database. Disabled = unrestricted.
        var lockKey = request.Type == BroadcastType.AllUsers
            ? FeatureKeys.CanBroadcastAllUsers
            : FeatureKeys.CanBroadcastEventParticipants;
        await EnsureLockAsync(botId, lockKey, ct);

        // Recipient-count cap from plan.
        var capKey = request.Type == BroadcastType.AllUsers
            ? FeatureKeys.MaxBroadcastRecipients
            : FeatureKeys.MaxEventBroadcastRecipients;
        await features.EnsureWithinLimitAsync(botId, capKey, recipients.Count, ct);

        var broadcast = new Broadcast
        {
            BotInstanceId = botId,
            Type = request.Type,
            EventId = request.EventId,
            SourcePayloadJson = JsonSerializer.Serialize(new { request.Text }),
            PreviewPayloadJson = JsonSerializer.Serialize(new { request.Text }),
            Status = BroadcastStatus.Queued,
            RecipientCount = recipients.Count,
            CreatedByAdminId = Guid.Parse(ctx.ActorId!)
        };

        broadcast.Recipients = recipients.Select(r => new BroadcastRecipient
        {
            BroadcastId = broadcast.Id,
            BotUserId = r.BotUserId,
            TelegramUserId = r.TelegramUserId,
            Status = BroadcastRecipientStatus.Pending
        }).ToList();

        db.Broadcasts.Add(broadcast);

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Broadcast.Queue", "Broadcast", broadcast.Id, success: true,
            metadata: new { request.Type, recipients.Count });

        await db.SaveChangesAsync(ct);

        return ToDto(broadcast);
    }

    /// <summary>
    /// Capability LOCK: blocks only while the owner has ENABLED this limitation
    /// in the plan. Disabled = the feature is unrestricted (owner decision).
    /// </summary>
    private async Task EnsureLockAsync(Guid botId, string key, CancellationToken ct)
    {
        var limit = await features.GetAsync(botId, key, ct);
        if (limit.IsEnabled)
        {
            throw new BusinessRuleException("PlanLimitExceeded",
                $"Broadcasts are locked by plan limitation '{key}'. Ask the platform owner to disable it.");
        }
    }

    /// <summary>
    /// Audience resolution: AllUsers → every user not admin-blocked and not
    /// Telegram-blocked; EventParticipants → Telegram identities of confirmed
    /// participants' registrants for that event.
    /// </summary>
    private async Task<List<(Guid BotUserId, long TelegramUserId)>> ResolveRecipientsAsync(
        BroadcastType type, Guid? eventId, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        if (type == BroadcastType.AllUsers)
        {
            return await db.BotUsers
                .Where(u => clientBotIds.Contains(u.BotInstanceId) && !u.IsAdminBlocked && !u.IsTelegramBlocked)
                .Select(u => new ValueTuple<Guid, long>(u.Id, u.TelegramUserId))
                .ToListAsync(ct);
        }

        if (eventId is null)
        {
            throw new BusinessRuleException("EventRequired", "EventId required for this broadcast type.");
        }

        return await db.Registrations
            .Where(r => clientBotIds.Contains(r.BotInstanceId) && r.EventId == eventId &&
                        r.Status == RegistrationStatus.Confirmed && !r.BotUser.IsAdminBlocked)
            .Select(r => new ValueTuple<Guid, long>(r.BotUserId, r.BotUser.TelegramUserId))
            .Distinct()
            .ToListAsync(ct);
    }


    internal static BroadcastStatusDto ToDto(Broadcast b) =>
        new(b.Id, b.Type, b.Status, b.RecipientCount, b.SuccessCount, b.FailedCount, b.CompletedAt);
}





