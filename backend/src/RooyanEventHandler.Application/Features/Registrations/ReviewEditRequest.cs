using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Admin;
using RooyanEventHandler.Application.Features.Events;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Domain.ValueObjects;

namespace RooyanEventHandler.Application.Features.Registrations;

/// <summary>Admin approves a pending edit request — FIRST valid approval wins (spec §9.2).</summary>
public sealed record ApproveEditRequestCommand : ICommand, IAdminRequest
{
    /// <summary>Edit request to approve.</summary>
    public Guid EditRequestId { get; init; }
}

/// <summary>Admin rejects with a mandatory reason (spec §14).</summary>
public sealed record RejectEditRequestCommand : ICommand, IAdminRequest
{
    /// <summary>Edit request to reject.</summary>
    public Guid EditRequestId { get; init; }

    /// <summary>Reason delivered to the requester.</summary>
    public string Reason { get; init; } = string.Empty;
}

/// <summary>
/// Implements both review transitions. Concurrency: the Pending → terminal
/// transition is guarded by the PostgreSQL xmin rowversion on the edit request,
/// so two simultaneous approvals cannot both apply (first commit wins).
/// </summary>
public sealed class EditRequestReviewHandlers(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) :
    IRequestHandler<ApproveEditRequestCommand>,
    IRequestHandler<RejectEditRequestCommand>
{
    /// <inheritdoc />
    public async Task Handle(ApproveEditRequestCommand request, CancellationToken ct)
        => await ReviewAsync(request.EditRequestId, approve: true, reason: null, ct);

    /// <inheritdoc />
    public async Task Handle(RejectEditRequestCommand request, CancellationToken ct)
        => await ReviewAsync(request.EditRequestId, approve: false, request.Reason, ct);

    /// <summary>Shared review logic: guard state → apply or store reason → notify user.</summary>
    private async Task ReviewAsync(Guid editRequestId, bool approve, string? reason, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);
        var adminId = Guid.Parse(ctx.ActorId!);

        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        var edit = await db.RegistrationEditRequests
            .FirstOrDefaultAsync(er => er.Id == editRequestId && clientBotIds.Contains(er.BotInstanceId), ct)
            ?? throw new NotFoundException(nameof(RegistrationEditRequest), editRequestId);

        // First-valid-approval-wins: anything not pending is already decided.
        if (edit.Status != RegistrationEditRequestStatus.Pending)
        {
            AuditWriter.Add(db, now.UtcNow, botId, ActorType.BotAdmin, ctx.ActorId,
                approve ? "Registration.ApproveEdit" : "Registration.RejectEdit",
                "RegistrationEditRequest", edit.Id, success: false, failureReason: "AlreadyReviewed");
            await db.SaveChangesAsync(ct);
            return;
        }

        if (!approve && string.IsNullOrWhiteSpace(reason))
        {
            throw new BusinessRuleException("ReasonRequired", "A rejection reason is required.");
        }

        edit.ReviewedByAdminId = adminId;
        edit.ReviewedAt = now.UtcNow;

        var registration = await db.Registrations
            .Include(r => r.Participants).ThenInclude(p => p.Person)
            .FirstAsync(r => r.Id == edit.RegistrationId, ct);

        if (approve)
        {
            edit.Status = RegistrationEditRequestStatus.Approved;
            await ReplaceParticipantsAsync(registration, edit.NewPayloadJson, ct);
        }
        else
        {
            edit.Status = RegistrationEditRequestStatus.Rejected;
            edit.RejectReason = reason;
        }

        db.Notifications.Add(new Notification
        {
            BotInstanceId = botId,
            NotificationKey = approve ? "RegistrationEditApproved" : "RegistrationEditRejected",
            RecipientScope = RecipientScopeType.User,
            RecipientId = registration.BotUserId,
            PayloadJson = JsonSerializer.Serialize(new
            {
                RegistrationId = registration.Id,
                Reason = reason ?? string.Empty
            }),
            ScheduledAt = now.UtcNow
        });

        AuditWriter.Add(db, now.UtcNow, botId, ActorType.BotAdmin, ctx.ActorId,
            approve ? "Registration.ApproveEdit" : "Registration.RejectEdit",
            "RegistrationEditRequest", edit.Id, success: true);

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Applies approved participant data: reuses/creates Person rows by phone and
    /// rebuilds the ordered participant list of the registration.
    /// </summary>
    private async Task ReplaceParticipantsAsync(Registration registration, string newPayloadJson, CancellationToken ct)
    {
        var incoming = JsonSerializer.Deserialize<List<Contracts.Registrations.ParticipantInputDto>>(newPayloadJson)
                       ?? throw new ConflictException("InvalidPayload", "Stored payload is unreadable.");

        // Soft-remove current participant rows.
        foreach (var row in registration.Participants)
        {
            row.DeletedAt = now.UtcNow;
        }

        var botId = registration.BotInstanceId;
        for (var i = 0; i < incoming.Count; i++)
        {
            var line = incoming[i];
            var phone = PhoneNumber.Parse(line.PhoneNumber);

            var person = await db.Persons
                .FirstOrDefaultAsync(p => p.BotInstanceId == botId && p.DeletedAt == null &&
                                          p.PhoneNumberNormalized == phone.Normalized, ct);

            if (person is null)
            {
                person = new Person
                {
                    BotInstanceId = botId,
                    FirstName = line.FirstName.Trim(),
                    LastName = line.LastName.Trim(),
                    PhoneNumber = phone.Raw,
                    PhoneNumberNormalized = phone.Normalized
                };
                db.Persons.Add(person);
            }
            else
            {
                person.FirstName = line.FirstName.Trim();
                person.LastName = line.LastName.Trim();
            }

            db.RegistrationParticipants.Add(new RegistrationParticipant
            {
                RegistrationId = registration.Id,
                PersonId = person.Id,
                Position = i,
                IsMain = i == 0
            });
        }
    }
}
