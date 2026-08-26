using RooyanEventHandler.Contracts.Events;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Events;

/// <summary>One event the user attended (confirmed registration) — no price/capacity.</summary>
public sealed record MyEventDto(
    Guid EventId,
    Guid RegistrationId,
    string Name,
    string DateText,
    string TimeText,
    string LocationText,
    EventStatus Status);

/// <summary>Lists events the ACTING user attended via confirmed registrations.</summary>
public sealed record ListMyEventsQuery : IQuery<List<MyEventDto>>;

/// <summary>Orders newest first; cancelled events still listed with their status.</summary>
public sealed class ListMyEventsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListMyEventsQuery, List<MyEventDto>>
{
    /// <inheritdoc />
    public async Task<List<MyEventDto>> Handle(ListMyEventsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        var tg = ctx.TelegramUserId ?? throw new ForbiddenException("User identity required.");

        return await (from r in db.Registrations
                      join e in db.Events on r.EventId equals e.Id
                      where r.BotInstanceId == botId &&
                            r.BotUser.TelegramUserId == tg &&
                            r.Status == RegistrationStatus.Confirmed &&
                            e.DeletedAt == null
                      orderby e.StartsAtUtc descending
                      select new MyEventDto(
                          e.Id,
                          r.Id,
                          e.Name,
                          e.DateText,
                          e.TimeText,
                          e.LocationText,
                          e.Status))
            .ToListAsync(ct);
    }
}

