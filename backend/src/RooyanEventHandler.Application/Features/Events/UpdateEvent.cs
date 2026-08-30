using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Events;

/// <summary>Edits mutable fields of an existing event (spec §14 PATCH /api/events/{id}).</summary>
public sealed record UpdateEventCommand(Guid EventId) : ICommand, IAdminRequest
{
    /// <summary>New name (null = unchanged).</summary>
    public string? Name { get; init; }

    /// <summary>New description text.</summary>
    public string? DescriptionText { get; init; }

    /// <summary>New description entities JSON.</summary>
    public string? DescriptionEntitiesJson { get; init; }

    /// <summary>New capacity (null value + flag false = unchanged).</summary>
    public int? Capacity { get; init; }

    /// <summary>Whether Capacity should be applied.</summary>
    public bool ChangeCapacity { get; init; }

    /// <summary>Unlimited flag to apply.</summary>
    public bool IsUnlimitedCapacity { get; init; }

    /// <summary>New price per person (Rial). Existing invoices are snapshots and unaffected.</summary>
    public long? PriceRial { get; init; }

    /// <summary>New date text.</summary>
    public string? DateText { get; init; }

    /// <summary>New time text.</summary>
    public string? TimeText { get; init; }

    /// <summary>Parsed UTC start.</summary>
    public DateTimeOffset? StartsAtUtc { get; init; }

    /// <summary>New location text.</summary>
    public string? LocationText { get; init; }

    /// <summary>Latitude.</summary>
    public double? LocationLatitude { get; init; }

    /// <summary>Longitude.</summary>
    public double? LocationLongitude { get; set; }

    /// <summary>Poster file id (legacy).</summary>
    public string? PosterFileId { get; init; }

    /// <summary>Poster image raw bytes for cross-bot serving.</summary>
    public byte[]? PosterFileContent { get; init; }

    /// <summary>Poster image MIME type.</summary>
    public string? PosterMimeType { get; init; }

    /// <summary>Bump guides so bots refresh caches.</summary>
    public bool TouchGuides { get; init; }
}

/// <summary>Validates partial-update invariants of <see cref="UpdateEventCommand"/>.</summary>
public sealed class UpdateEventValidator : AbstractValidator<UpdateEventCommand>
{
    /// <summary>Builds the rule set.</summary>
    public UpdateEventValidator()
    {
        RuleFor(x => x.EventId).NotEmpty();
        RuleFor(x => x.Name).MaximumLength(200);
        RuleFor(x => x.Capacity).GreaterThan(0).When(x => x.ChangeCapacity && !x.IsUnlimitedCapacity);
        RuleFor(x => x.PriceRial).GreaterThanOrEqualTo(0);
    }
}

/// <summary>
/// Applies event edits. Business rules enforced here:
/// - capacity may never drop below confirmed participants (spec §8.1);
/// - reopening a previously-over-capacity-closed event fires EventCapacityIncreased
///   notifications when occupancy falls below capacity.
/// </summary>
public sealed class UpdateEventHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<UpdateEventCommand>
{
    /// <inheritdoc />
    public async Task Handle(UpdateEventCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var @event = await db.Events.FirstOrDefaultAsync(e => e.Id == request.EventId && e.BotInstanceId == botId, ct)
                     ?? throw new NotFoundException(nameof(Domain.Entities.Event), request.EventId);

        // Capacity reduction guard — count confirmed people first.
        if (request.ChangeCapacity && !request.IsUnlimitedCapacity)
        {
            var confirmed = await CountConfirmedAsync(request.EventId, ct);
            if (!CapacityRulesCheck(confirmed, request.Capacity))
            {
                throw new ConflictException(
                    "CapacityBelowConfirmed",
                    "Capacity cannot be reduced below confirmed participants.");
            }
        }

        if (request.Name is not null) @event.Name = request.Name.Trim();
        if (request.DescriptionText is not null) @event.DescriptionText = request.DescriptionText;
        if (request.DescriptionEntitiesJson is not null) @event.DescriptionEntitiesJson = request.DescriptionEntitiesJson;
        if (request.ChangeCapacity)
        {
            @event.Capacity = request.IsUnlimitedCapacity ? null : request.Capacity;
            @event.IsUnlimitedCapacity = request.IsUnlimitedCapacity;

            // Raising capacity reopens an over-capacity-closed event (spec §8.1).
            if (@event.OverCapacityClosed)
            {
                var (confirmed2, reserved2) = await OccupancyAsync(@event.Id, ct);
                var occupied = confirmed2 + reserved2;
                if (@event.IsUnlimitedCapacity || (@event.Capacity.HasValue && occupied < @event.Capacity.Value))
                {
                    @event.OverCapacityClosed = false;
                    QueueCapacityReopenedNotifications(@event);
                }
            }
        }
        if (request.PriceRial is not null) @event.PriceRial = request.PriceRial.Value;
        if (request.DateText is not null) @event.DateText = request.DateText;
        if (request.TimeText is not null) @event.TimeText = request.TimeText;
        if (request.StartsAtUtc is not null) @event.StartsAtUtc = request.StartsAtUtc;
        if (request.LocationText is not null) @event.LocationText = request.LocationText;
        if (request.LocationLatitude is not null) @event.LocationLatitude = request.LocationLatitude;
        if (request.LocationLongitude is not null) @event.LocationLongitude = request.LocationLongitude;
        if (request.PosterFileId is not null) @event.PosterFileId = request.PosterFileId;
        if (request.PosterFileContent is not null) @event.PosterFileContent = request.PosterFileContent;
        if (request.PosterMimeType is not null) @event.PosterMimeType = request.PosterMimeType;
        if (request.TouchGuides) @event.GuideVersion++;

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Event.Update", "Event", @event.Id, success: true);

        await db.SaveChangesAsync(ct);
    }

    private async Task<int> CountConfirmedAsync(Guid eventId, CancellationToken ct) =>
        await db.RegistrationParticipants
            .Where(rp => rp.Registration.EventId == eventId &&
                         rp.Registration.Status == RegistrationStatus.Confirmed)
            .CountAsync(ct);

    private async Task<(int Confirmed, int Reserved)> OccupancyAsync(Guid eventId, CancellationToken ct)
    {
        var confirmed = await db.RegistrationParticipants
            .Where(rp => rp.Registration.EventId == eventId &&
                         rp.Registration.Status == RegistrationStatus.Confirmed)
            .CountAsync(ct);

        var reserved = await db.Reservations
            .Where(r => r.EventId == eventId && r.Status == ReservationStatus.Active)
            .SumAsync(r => (int?)r.ParticipantCount, ct) ?? 0;

        return (confirmed, reserved);
    }

    private static bool CapacityRulesCheck(int confirmed, int? newCapacity) =>
        newCapacity is null || newCapacity >= confirmed;

    /// <summary>Schedules EventCapacityIncreased notifications for eligible users.</summary>
    private void QueueCapacityReopenedNotifications(Domain.Entities.Event @event)
    {
        db.Notifications.Add(new Domain.Entities.Notification
        {
            BotInstanceId = @event.BotInstanceId,
            NotificationKey = "EventCapacityIncreased",
            RecipientScope = RecipientScopeType.EligibleUsers,
            RecipientId = @event.Id,
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                EventId = @event.Id,
                EventName = @event.Name,
                DateText = @event.DateText,
                TimeText = @event.TimeText
            }),
            ScheduledAt = now.UtcNow
        });
    }
}
