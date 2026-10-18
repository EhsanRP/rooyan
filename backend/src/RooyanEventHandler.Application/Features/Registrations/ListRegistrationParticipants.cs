using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Contracts.Registrations;
using RooyanEventHandler.Domain.Entities;

namespace RooyanEventHandler.Application.Features.Registrations;

/// <summary>Lists the attendees (group leader + companions) of one registration.</summary>
public sealed record ListRegistrationParticipantsQuery(Guid RegistrationId)
    : IQuery<List<RegistrationParticipantDto>>;

/// <summary>Returns leader-first attendee rows of a registration owned by the caller's bot.</summary>
public sealed class ListRegistrationParticipantsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListRegistrationParticipantsQuery, List<RegistrationParticipantDto>>
{
    /// <inheritdoc />
    public async Task<List<RegistrationParticipantDto>> Handle(ListRegistrationParticipantsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        // Registrar-bot ownership check (events belong to admin bots, registrations
        // to client bots — the caller must own the registration's bot instance).
        var registration = await db.Registrations
            .FirstOrDefaultAsync(r => r.Id == request.RegistrationId &&
                                      r.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(Registration), request.RegistrationId);

        return await db.RegistrationParticipants
            .Where(rp => rp.RegistrationId == registration.Id)
            .OrderByDescending(rp => rp.IsMain)
            .ThenBy(rp => rp.Position)
            .Select(rp => new RegistrationParticipantDto(
                rp.Person.FirstName,
                rp.Person.LastName,
                rp.IsMain))
            .ToListAsync(ct);
    }
}
