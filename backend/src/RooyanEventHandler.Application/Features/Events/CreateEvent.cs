using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Events;

/// <summary>Creates a new event for the caller's tenant (spec §11.1).</summary>
public sealed record CreateEventCommand : ICommand<CreateEventResult>, IAdminRequest
{
    /// <summary>Event name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Description plain text.</summary>
    public string DescriptionText { get; init; } = string.Empty;

    /// <summary>Description Telegram entities JSON (formatting preservation).</summary>
    public string? DescriptionEntitiesJson { get; init; }

    /// <summary>Capacity in PEOPLE; null when unlimited.</summary>
    public int? Capacity { get; init; }

    /// <summary>True for unlimited capacity.</summary>
    public bool IsUnlimitedCapacity { get; init; }

    /// <summary>Ticket price per person (Rial).</summary>
    public long PriceRial { get; init; }

    /// <summary>Date display text as captured.</summary>
    public string DateText { get; init; } = string.Empty;

    /// <summary>Time display text as captured.</summary>
    public string TimeText { get; init; } = string.Empty;

    /// <summary>Parsed UTC start when parseable (drives reminders).</summary>
    public DateTimeOffset? StartsAtUtc { get; init; }

    /// <summary>Location free text.</summary>
    public string LocationText { get; init; } = string.Empty;

    /// <summary>Optional location latitude.</summary>
    public double? LocationLatitude { get; init; }

    /// <summary>Optional location longitude.</summary>
    public double? LocationLongitude { get; init; }

/// <summary>Poster photo Telegram file id (legacy).</summary>
    public string? PosterFileId { get; init; }

    /// <summary>Poster image raw bytes for cross-bot serving.</summary>
    public byte[]? PosterFileContent { get; init; }

    /// <summary>Poster image MIME type.</summary>
    public string? PosterMimeType { get; init; }

    /// <summary>Over-capacity policy for this event.</summary>
    public RegistrationOverCapacityPolicy OverCapacityPolicy { get; init; }
        = RegistrationOverCapacityPolicy.RejectOverCapacity;

    /// <summary>Initial guide sections (optional).</summary>
    public List<GuideSectionDto> Guides { get; init; } = [];
}

/// <summary>Validates <see cref="CreateEventCommand"/> field rules before handler execution.</summary>
public sealed class CreateEventValidator : AbstractValidator<CreateEventCommand>
{
    /// <summary>Builds the validation rule set.</summary>
    public CreateEventValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.PriceRial).GreaterThanOrEqualTo(0);
        RuleFor(x => x.DateText).NotEmpty().MaximumLength(50);
        RuleFor(x => x.TimeText).NotEmpty().MaximumLength(50);
        RuleFor(x => x.LocationText).MaximumLength(300);

        // Business invariant: unlimited flag and null capacity must agree.
        RuleFor(x => x)
            .Must(x => x.IsUnlimitedCapacity || x.Capacity is > 0)
            .WithMessage("Provide a positive capacity or mark the event as unlimited.");

        RuleForEach(x => x.Guides).ChildRules(g =>
        {
            g.RuleFor(s => s.Title).NotEmpty().MaximumLength(200);
            g.RuleFor(s => s.ContentText).NotEmpty();
        });
    }
}

/// <summary>Handles event creation: plan-limit checks, token generation, NewEvent notification queueing.</summary>
/// <param name="db">Database facade.</param>
/// <param name="ctx">Caller identity.</param>
/// <param name="now">Clock.</param>
/// <param name="features">Plan limit checker.</param>
public sealed class CreateEventHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    IFeatureLimitService features) : IRequestHandler<CreateEventCommand, CreateEventResult>
{
    /// <inheritdoc />
    public async Task<CreateEventResult> Handle(CreateEventCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        // Plan limits (spec §17): total and active event caps.
        var totalEvents = await db.Events.CountAsync(e => e.BotInstanceId == botId, ct);
        await features.EnsureWithinLimitAsync(botId, FeatureKeys.MaxTotalEvents, totalEvents, ct);
        var activeEvents = await db.Events.CountAsync(e => e.BotInstanceId == botId && e.Status == EventStatus.Active, ct);
        await features.EnsureWithinLimitAsync(botId, FeatureKeys.MaxActiveEvents, activeEvents, ct);

var @event = new Domain.Entities.Event
        {
            BotInstanceId = botId,
            Name = request.Name.Trim(),
            DescriptionText = request.DescriptionText,
            DescriptionEntitiesJson = request.DescriptionEntitiesJson,
            Capacity = request.IsUnlimitedCapacity ? null : request.Capacity,
            IsUnlimitedCapacity = request.IsUnlimitedCapacity,
            PriceRial = request.PriceRial,
            DateText = request.DateText,
            TimeText = request.TimeText,
            StartsAtUtc = request.StartsAtUtc,
            LocationText = request.LocationText,
            LocationLatitude = request.LocationLatitude,
            LocationLongitude = request.LocationLongitude,
            PosterFileId = request.PosterFileId,
            PosterFileContent = request.PosterFileContent,
            PosterMimeType = request.PosterMimeType,
            Status = EventStatus.Active,
            RegistrationOverCapacityPolicy = request.OverCapacityPolicy,
            DeepLinkToken = DeepLink.GenerateToken()
        };

        @event.Guides = request.Guides.Select((g, i) => new Domain.Entities.EventGuide
        {
            BotInstanceId = botId,
            EventId = @event.Id,
            Title = g.Title,
            ContentText = g.ContentText,
            ContentEntitiesJson = g.ContentEntitiesJson,
            SortOrder = i
        }).ToList();

        db.Events.Add(@event);

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Event.Create", "Event", @event.Id, success: true);

        await db.SaveChangesAsync(ct);

        return new CreateEventResult(@event.Id, @event.DeepLinkToken);
    }
}

