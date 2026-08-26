using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Contracts.Registrations;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Domain.ValueObjects;

namespace RooyanEventHandler.Application.Features.Registrations;

/// <summary>User requests a participant-list edit (spec §9.2). One pending request per registration.</summary>
public sealed record RequestRegistrationEditCommand : ICommand
{
    /// <summary>Target registration.</summary>
    public Guid RegistrationId { get; init; }

    /// <summary>Full new participant list (replaces the old one when approved).</summary>
    public List<ParticipantInputDto> NewParticipants { get; init; } = [];
}

/// <inheritdoc />
public sealed class RequestRegistrationEditHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<RequestRegistrationEditCommand>
{
    /// <inheritdoc />
    public async Task Handle(RequestRegistrationEditCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        var user = await db.BotUsers
            .FirstOrDefaultAsync(u => u.TelegramUserId == ctx.TelegramUserId && u.BotInstanceId == botId, ct)
            ?? throw new ForbiddenException("Unknown user for this bot.");

        var registration = await db.Registrations
            .Include(r => r.Participants)
            .ThenInclude(p => p.Person)
            .FirstOrDefaultAsync(r => r.Id == request.RegistrationId && r.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(Registration), request.RegistrationId);

        if (registration.BotUserId != user.Id)
        {
            throw new ForbiddenException("Registration belongs to another user.");
        }

        // Owner decision: only ONE pending edit request per registration.
        var hasPending = await db.RegistrationEditRequests
            .AnyAsync(er => er.RegistrationId == registration.Id &&
                            er.Status == RegistrationEditRequestStatus.Pending, ct);
        if (hasPending)
        {
            throw new ConflictException("PendingEditExists", "An edit request is already awaiting review.");
        }

        var oldPayload = registration.Participants
            .OrderBy(p => p.Position)
            .Select(p => new ParticipantInputDto(p.Person.FirstName, p.Person.LastName, p.Person.PhoneNumberNormalized))
            .ToList();

        var editRequest = new RegistrationEditRequest
        {
            BotInstanceId = botId,
            RegistrationId = registration.Id,
            RequestedByBotUserId = user.Id,
            Status = RegistrationEditRequestStatus.Pending,
            OldPayloadJson = JsonSerializer.Serialize(oldPayload),
            NewPayloadJson = JsonSerializer.Serialize(request.NewParticipants)
        };
        db.RegistrationEditRequests.Add(editRequest);

        db.Notifications.Add(new Notification
        {
            BotInstanceId = botId,
            NotificationKey = "RegistrationEditRequested",
            RecipientScope = RecipientScopeType.AllAdmins,
            RecipientId = null,
            PayloadJson = JsonSerializer.Serialize(new
            {
                EditRequestId = editRequest.Id, // client-side Guid — available before saving
                RegistrationId = registration.Id,
                UserTelegramUserId = user.TelegramUserId
            }),
            ScheduledAt = now.UtcNow
        });

        AuditWriter.Add(db, now.UtcNow, botId, ActorType.BotUser, ctx.ActorId,
            "Registration.RequestEdit", "RegistrationEditRequest", registration.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}
