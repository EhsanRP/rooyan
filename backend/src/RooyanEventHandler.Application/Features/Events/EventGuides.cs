using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Entities;

namespace RooyanEventHandler.Application.Features.Events;

/// <summary>Maximum active guide sections per event (owner decision).</summary>
public static class EventGuideLimits
{
    /// <summary>Hard cap enforced on add.</summary>
    public const int MaxGuidesPerEvent = 10;
}

/// <summary>Adds one guide section to an event (admin bot → guides menu).</summary>
public sealed record AddEventGuideCommand : ICommand<GuideSectionViewDto>, IAdminRequest
{
    /// <summary>Parent event.</summary>
    public Guid EventId { get; init; }

    /// <summary>Section title.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Section body.</summary>
    public string ContentText { get; init; } = string.Empty;
}

/// <summary>Validates guide creation.</summary>
public sealed class AddEventGuideValidator : AbstractValidator<AddEventGuideCommand>
{
    /// <summary>Builds the rule set.</summary>
    public AddEventGuideValidator()
    {
        RuleFor(x => x.EventId).NotEmpty();
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.ContentText).NotEmpty().MaximumLength(4000);
    }
}

/// <summary>Appends the section at the end of the event's guide list.</summary>
public sealed class AddEventGuideHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    IFeatureLimitService features) : IRequestHandler<AddEventGuideCommand, GuideSectionViewDto>
{
    /// <inheritdoc />
    public async Task<GuideSectionViewDto> Handle(AddEventGuideCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);
        await features.EnsureBotWritableAsync(botId, ct);

        var @event = await db.Events
            .FirstOrDefaultAsync(e => e.Id == request.EventId && e.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(Event), request.EventId);

        var activeCount = await db.EventGuides
            .CountAsync(g => g.EventId == @event.Id && g.BotInstanceId == botId && g.DeletedAt == null && g.IsActive, ct);
        if (activeCount >= EventGuideLimits.MaxGuidesPerEvent)
        {
            throw new BusinessRuleException("GuideLimitReached",
                $"An event can have at most {EventGuideLimits.MaxGuidesPerEvent} guide sections.");
        }

        var maxOrder = await db.EventGuides
            .Where(g => g.EventId == @event.Id && g.DeletedAt == null)
            .MaxAsync(g => (int?)g.SortOrder, ct) ?? -1;

        var guide = new EventGuide
        {
            BotInstanceId = botId,
            EventId = @event.Id,
            Title = request.Title.Trim(),
            ContentText = request.ContentText,
            SortOrder = maxOrder + 1,
            IsActive = true
        };
        db.EventGuides.Add(guide);
        @event.GuideVersion++;

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Event.GuideAdd", "EventGuide", guide.Id, success: true);

        await db.SaveChangesAsync(ct);

        return new GuideSectionViewDto(guide.Id, guide.Title, guide.ContentText);
    }
}

/// <summary>Edits a guide section's title and/or body (at least one required).</summary>
public sealed record UpdateEventGuideCommand : ICommand, IAdminRequest
{
    /// <summary>Parent event.</summary>
    public Guid EventId { get; init; }

    /// <summary>Target section.</summary>
    public Guid GuideId { get; init; }

    /// <summary>New title (null = unchanged).</summary>
    public string? Title { get; init; }

    /// <summary>New body (null = unchanged).</summary>
    public string? ContentText { get; init; }
}

/// <summary>Applies the edit and bumps the guide version so bots refresh caches.</summary>
public sealed class UpdateEventGuideHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    IFeatureLimitService features) : IRequestHandler<UpdateEventGuideCommand>
{
    /// <inheritdoc />
    public async Task Handle(UpdateEventGuideCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);
        await features.EnsureBotWritableAsync(botId, ct);

        var @event = await db.Events
            .FirstOrDefaultAsync(e => e.Id == request.EventId && e.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(Event), request.EventId);

        var guide = await db.EventGuides
            .FirstOrDefaultAsync(g => g.Id == request.GuideId &&
                                      g.EventId == @event.Id &&
                                      g.BotInstanceId == botId &&
                                      g.DeletedAt == null, ct)
            ?? throw new NotFoundException(nameof(EventGuide), request.GuideId);

        if (request.Title is not null)
        {
            if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 200)
            {
                throw new BusinessRuleException("ValidationError", "Guide title must be 1–200 characters.");
            }
            guide.Title = request.Title.Trim();
        }

        if (request.ContentText is not null)
        {
            if (string.IsNullOrWhiteSpace(request.ContentText) || request.ContentText.Length > 4000)
            {
                throw new BusinessRuleException("ValidationError", "Guide content must be 1–4000 characters.");
            }
            guide.ContentText = request.ContentText;
        }

        @event.GuideVersion++;

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Event.GuideUpdate", "EventGuide", guide.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Soft-deletes a guide section (hidden from users, kept for history).</summary>
public sealed record DeleteEventGuideCommand(Guid EventId, Guid GuideId) : ICommand, IAdminRequest;

/// <summary>Marks the section deleted and bumps the guide version.</summary>
public sealed class DeleteEventGuideHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    IFeatureLimitService features) : IRequestHandler<DeleteEventGuideCommand>
{
    /// <inheritdoc />
    public async Task Handle(DeleteEventGuideCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);
        await features.EnsureBotWritableAsync(botId, ct);

        var @event = await db.Events
            .FirstOrDefaultAsync(e => e.Id == request.EventId && e.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(Event), request.EventId);

        var guide = await db.EventGuides
            .FirstOrDefaultAsync(g => g.Id == request.GuideId &&
                                      g.EventId == @event.Id &&
                                      g.BotInstanceId == botId &&
                                      g.DeletedAt == null, ct)
            ?? throw new NotFoundException(nameof(EventGuide), request.GuideId);

        guide.DeletedAt = now.UtcNow;
        guide.IsActive = false;
        @event.GuideVersion++;

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Event.GuideDelete", "EventGuide", guide.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}
