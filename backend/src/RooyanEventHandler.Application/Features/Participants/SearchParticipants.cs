using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Admin;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Domain.Entities;

namespace RooyanEventHandler.Application.Features.Participants;

/// <summary>One participant search hit.</summary>
public sealed record ParticipantSearchItemDto(
    Guid RegistrationId,
    Guid PersonId,
    Guid EventId,
    string EventName,
    string FirstName,
    string LastName,
    string PhoneNumber,
    bool IsMain,
    string RegistrationStatus,
    Guid? BotUserId,
    long? TelegramUserId);

/// <summary>Server-side paginated participant search by name/phone (spec §11.3 step 1).</summary>
public sealed record SearchParticipantsQuery : PagedRequest, IQuery<PagedResult<ParticipantSearchItemDto>>
{
    /// <summary>Optional event filter.</summary>
    public Guid? EventId { get; init; }

    /// <summary>Free-text name/phone filter (case-insensitive contains).</summary>
    public string? Term { get; init; }
}

/// <summary>Executes the paged search over active registration participants.</summary>
public sealed class SearchParticipantsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<SearchParticipantsQuery, PagedResult<ParticipantSearchItemDto>>
{
    /// <inheritdoc />
    public async Task<PagedResult<ParticipantSearchItemDto>> Handle(SearchParticipantsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        var query = db.RegistrationParticipants
            .AsNoTracking()
            .Where(rp => clientBotIds.Contains(rp.Registration.BotInstanceId) && rp.DeletedAt == null);

        if (request.EventId is { } eventId)
        {
            query = query.Where(rp => rp.Registration.EventId == eventId);
        }

        if (!string.IsNullOrWhiteSpace(request.Term))
        {
            var term = request.Term.Trim();
            // Provider-agnostic case-insensitive contains (translates to ILIKE on PostgreSQL).
            query = query.Where(rp =>
                rp.Person.FirstName.ToLower().Contains(term.ToLower()) ||
                rp.Person.LastName.ToLower().Contains(term.ToLower()) ||
                rp.Person.PhoneNumberNormalized.Contains(term));
        }

        var total = await query.CountAsync(ct);

        var items = await query
            .OrderBy(rp => rp.Registration.CreatedAt)
            .ThenBy(rp => rp.Position)
            .Skip((Math.Max(1, request.Page) - 1) * request.PageSize)
            .Take(request.PageSize)
            .Select(rp => new ParticipantSearchItemDto(
                rp.RegistrationId,
                rp.PersonId,
                rp.Registration.EventId,
                rp.Registration.Event.Name,
                rp.Person.FirstName,
                rp.Person.LastName,
                rp.Person.PhoneNumberNormalized,
                rp.IsMain,
                rp.Registration.Status.ToString(),
                rp.Registration.BotUserId,
                (long?)rp.Registration.BotUser.TelegramUserId))
            .ToListAsync(ct);

        return new PagedResult<ParticipantSearchItemDto>(items, request.Page, request.PageSize, total);
    }
}


