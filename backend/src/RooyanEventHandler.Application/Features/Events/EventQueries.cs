using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Events;

/// <summary>Gets poster file content for serving the event poster image.</summary>
public sealed record GetPosterFileContentQuery(Guid EventId) : IQuery<PosterFileContentResult?>;

/// <summary>Result containing poster file data.</summary>
public sealed record PosterFileContentResult(byte[] Content, string MimeType, string FileName);

/// <summary>
/// Returns the poster image bytes for serving to client bots.
/// </summary>
public sealed class GetPosterFileContentHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<GetPosterFileContentQuery, PosterFileContentResult?>
{
    /// <inheritdoc />
    public async Task<PosterFileContentResult?> Handle(GetPosterFileContentQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        // Resolve the effective BotInstanceId for client bots.
        var effectiveBotId = await ResolveEventBotIdAsync(botId, ct);

        var e = await db.Events
            .FirstOrDefaultAsync(ev => ev.Id == request.EventId && ev.BotInstanceId == effectiveBotId, ct);

        if (e is null || e.PosterFileContent is null || e.PosterFileContent.Length == 0)
        {
            return null;
        }

        var mimeType = string.IsNullOrWhiteSpace(e.PosterMimeType) ? "image/jpeg" : e.PosterMimeType;
        var fileName = $"poster_{e.Id}.jpg";

        return new PosterFileContentResult(e.PosterFileContent, mimeType, fileName);
    }

    /// <summary>
    /// If this bot is a client bot (has AdminBotInstanceId), return the admin bot's Id
    /// so events created by admin are visible to the client bot.
    /// </summary>
    private async Task<Guid> ResolveEventBotIdAsync(Guid botId, CancellationToken ct)
    {
        var bot = await db.BotInstances
            .FirstOrDefaultAsync(b => b.Id == botId && b.DeletedAt == null, ct);
        return bot?.AdminBotInstanceId ?? botId;
    }
}

/// <summary>Lists events for the tenant (spec §14 GET /api/events).</summary>
public sealed record ListEventsQuery : PagedRequest, IQuery<PagedResult<EventSummaryDto>>
{
    /// <summary>Filter by status; null = all non-deleted.</summary>
    public EventStatus? Status { get; init; }
}

/// <summary>Projects the event list with live occupancy so bots can hide Register buttons.</summary>
public sealed class ListEventsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListEventsQuery, PagedResult<EventSummaryDto>>
{
    /// <inheritdoc />
    public async Task<PagedResult<EventSummaryDto>> Handle(ListEventsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId
                    ?? throw new ForbiddenException("Bot credential required.");

        // Resolve the effective BotInstanceId: if this bot is a client bot,
        // events are stored under its paired admin bot.
        var effectiveBotId = await ResolveEventBotIdAsync(botId, ct);

        var query = db.Events.Where(e => e.BotInstanceId == effectiveBotId);

        if (request.Status is { } status)
        {
            query = query.Where(e => e.Status == status);
        }

        var total = await query.CountAsync(ct);

var items = await query
            .OrderBy(e => e.Status == EventStatus.Active ? 0 : 1)
            .ThenBy(e => e.StartsAtUtc ?? DateTimeOffset.MaxValue)
            .ThenByDescending(e => e.CreatedAt)
            .Skip((Math.Max(1, request.Page) - 1) * request.PageSize)
            .Take(request.PageSize)
            .Select(e => new
            {
                e.Id,
                e.Name,
                e.DateText,
                e.TimeText,
                e.LocationText,
                e.PriceRial,
                e.Status,
                e.IsUnlimitedCapacity,
                e.Capacity,
                Confirmed = e.Registrations.Where(r => r.Status == RegistrationStatus.Confirmed)
                    .Sum(r => (int?)r.ParticipantCount) ?? 0,
                Reserved = e.Reservations.Where(r => r.Status == ReservationStatus.Active)
                    .Sum(r => (int?)r.ParticipantCount) ?? 0,
                e.DeepLinkToken
            })
            .ToListAsync(ct);

        return new PagedResult<EventSummaryDto>(
            Items: items.Select(e =>
            {
                var occupied = e.Confirmed + e.Reserved;
                var isRegOpen = e.Status == EventStatus.Active &&
                                (e.IsUnlimitedCapacity ||
                                 (e.Capacity.HasValue && occupied < e.Capacity.Value));
                string? unavailable = null;
                if (!isRegOpen)
                {
                    if (e.Status == EventStatus.Cancelled) unavailable = "EventCancelled";
                    else if (e.Status == EventStatus.Completed) unavailable = "EventCompleted";
                    else if (!e.IsUnlimitedCapacity && e.Capacity.HasValue && occupied >= e.Capacity.Value) unavailable = "EventFull";
                }
                return new EventSummaryDto(
                    Id: e.Id,
                    BotInstanceId: botId,
                    Name: e.Name,
                    DateText: e.DateText,
                    TimeText: e.TimeText,
                    LocationText: e.LocationText,
                    PriceRial: e.PriceRial,
                    Status: e.Status,
                    IsUnlimitedCapacity: e.IsUnlimitedCapacity,
                    Capacity: e.Capacity,
                    OccupiedCount: occupied,
                    IsRegistrationOpen: isRegOpen,
                    UnavailableReason: unavailable,
                    DeepLinkToken: e.DeepLinkToken);
            }).ToList(),
            Page: request.Page,
            PageSize: request.PageSize,
            TotalCount: total);
    }

    /// <summary>
    /// If this bot is a client bot (has AdminBotInstanceId), return the admin bot's Id
    /// so events created by admin are visible to the client bot.
    /// </summary>
    private async Task<Guid> ResolveEventBotIdAsync(Guid botId, CancellationToken ct)
    {
        var bot = await db.BotInstances
            .FirstOrDefaultAsync(b => b.Id == botId && b.DeletedAt == null, ct);
        return bot?.AdminBotInstanceId ?? botId;
    }
}

/// <summary>Fetches one event with detail fields for the event screen.</summary>
public sealed record GetEventQuery(Guid EventId) : IQuery<EventDetailDto?>;

/// <summary>
/// Returns the detail DTO; <see cref="EventDetailDto.UnavailableReason"/> explains why registration
/// is blocked (full / cancelled / completed) so the bot can show the exact reason (spec §11.2 step 1).
/// </summary>
public sealed class GetEventHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<GetEventQuery, EventDetailDto?>
{
    /// <inheritdoc />
    public async Task<EventDetailDto?> Handle(GetEventQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        // Resolve the effective BotInstanceId for client bots.
        var effectiveBotId = await ResolveEventBotIdAsync(botId, ct);

        var e = await db.Events
            .Include(ev => ev.Guides.Where(g => g.IsActive))
            .FirstOrDefaultAsync(ev => ev.Id == request.EventId && ev.BotInstanceId == effectiveBotId, ct);

        if (e is null)
        {
            return null;
        }

        var confirmed = await db.Registrations
            .Where(r => r.EventId == e.Id && r.Status == RegistrationStatus.Confirmed)
            .SumAsync(r => (int?)r.ParticipantCount, ct) ?? 0;

        var reserved = await db.Reservations
            .Where(r => r.EventId == e.Id && r.Status == ReservationStatus.Active)
            .SumAsync(r => (int?)r.ParticipantCount, ct) ?? 0;

        string? unavailable =
            e.Status switch
            {
                EventStatus.Cancelled => "EventCancelled",
                EventStatus.Completed => "EventCompleted",
                _ => null
            };

        if (unavailable is null && !e.IsUnlimitedCapacity && e.Capacity is { } cap &&
            confirmed + reserved >= cap)
        {
            unavailable = "EventFull";
        }

var posterUrl = e.PosterFileContent != null && e.PosterFileContent.Length > 0
                ? $"/api/events/{e.Id}/poster"
                : null;

        return new EventDetailDto(
            e.Id,
            e.Name,
            e.DescriptionText,
            e.DescriptionEntitiesJson,
            e.DateText,
            e.TimeText,
            e.LocationText,
            e.LocationLatitude,
            e.LocationLongitude,
            e.PosterFileId,
            posterUrl,
            e.PriceRial,
            e.IsUnlimitedCapacity,
            e.Capacity,
            confirmed + reserved,
            confirmed,
            unavailable is null && e.Status == EventStatus.Active,
            unavailable,
            e.GuideVersion,
            e.Status,
            e.DeepLinkToken,
            e.Guides.OrderBy(g => g.SortOrder)
                .Select(g => new GuideSectionViewDto(g.Id, g.Title, g.ContentText))
                .ToList());
    }

    /// <summary>
    /// If this bot is a client bot (has AdminBotInstanceId), return the admin bot's Id
    /// so events created by admin are visible to the client bot.
    /// </summary>
    private async Task<Guid> ResolveEventBotIdAsync(Guid botId, CancellationToken ct)
    {
        var bot = await db.BotInstances
            .FirstOrDefaultAsync(b => b.Id == botId && b.DeletedAt == null, ct);
        return bot?.AdminBotInstanceId ?? botId;
    }
}


