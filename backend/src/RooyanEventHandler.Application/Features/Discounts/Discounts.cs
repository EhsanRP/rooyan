using RooyanEventHandler.Contracts.Admin;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Events;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Discounts;

/// <summary>Creates a discount code (spec §14 DiscountsController create).</summary>
public sealed record CreateDiscountCommand : ICommand<DiscountDto>, IAdminRequest
{
    /// <summary>Code text.</summary>
    public string Code { get; init; } = string.Empty;

    /// <summary>Public or private scope.</summary>
    public DiscountScopeType ScopeType { get; init; }

    /// <summary>Target user for private discounts.</summary>
    public Guid? UserId { get; init; }

    /// <summary>AllEvents or SpecificEvent.</summary>
    public DiscountApplicabilityType Applicability { get; init; }

    /// <summary>Target event for specific-event discounts.</summary>
    public Guid? EventId { get; init; }

    /// <summary>Percentage or fixed amount.</summary>
    public DiscountValueType DiscountType { get; init; }

    /// <summary>Percent 1–100 or Rial amount.</summary>
    public long Value { get; init; }

    /// <summary>Validity start.</summary>
    public DateTimeOffset? ValidFrom { get; init; }

    /// <summary>Validity end.</summary>
    public DateTimeOffset? ExpiresAt { get; init; }
}

/// <summary>Validates discount creation rules.</summary>
public sealed class CreateDiscountValidator : AbstractValidator<CreateDiscountCommand>
{
    /// <summary>Builds the rule set.</summary>
    public CreateDiscountValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Value).GreaterThan(0);

        // Percentage must be 1..100.
        RuleFor(x => x.Value).InclusiveBetween(1, 100)
            .When(x => x.DiscountType == DiscountValueType.Percentage);

        // Private scope requires a target user.
        RuleFor(x => x.UserId).NotNull()
            .When(x => x.ScopeType == DiscountScopeType.Private);

        // SpecificEvent applicability requires a target event.
        RuleFor(x => x.EventId).NotNull()
            .When(x => x.Applicability == DiscountApplicabilityType.SpecificEvent);
    }
}

/// <summary>Creates the code after enforcing MaxActiveDiscounts and per-bot code uniqueness.</summary>
public sealed class CreateDiscountHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    IFeatureLimitService features) : IRequestHandler<CreateDiscountCommand, DiscountDto>
{
    /// <inheritdoc />
    public async Task<DiscountDto> Handle(CreateDiscountCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        await features.EnsureBotWritableAsync(botId, ct);

        var activeCount = await db.Discounts.CountAsync(d => d.BotInstanceId == botId && d.IsActive, ct);
        await features.EnsureWithinLimitAsync(botId, FeatureKeys.MaxActiveDiscounts, activeCount, ct);

        // Per-scope caps (dormant unless the owner enables them).
        var scopeKey = request.ScopeType == DiscountScopeType.Private
            ? FeatureKeys.MaxPrivateDiscounts
            : FeatureKeys.MaxPublicDiscounts;
        var scopeCount = await db.Discounts.CountAsync(
            d => d.BotInstanceId == botId && d.IsActive && d.ScopeType == request.ScopeType, ct);
        await features.EnsureWithinLimitAsync(botId, scopeKey, scopeCount, ct);

        var code = request.Code.Trim().ToUpperInvariant();
        var exists = await db.Discounts
            .AnyAsync(d => d.BotInstanceId == botId && d.DeletedAt == null && d.IsActive && d.Code == code, ct);
        if (exists)
        {
            throw new ConflictException("DuplicateCode", "An active discount with this code already exists.");
        }

        var discount = new Discount
        {
            BotInstanceId = botId,
            Code = code,
            ScopeType = request.ScopeType,
            UserId = request.ScopeType == DiscountScopeType.Private ? request.UserId : null,
            Applicability = request.Applicability,
            EventId = request.Applicability == DiscountApplicabilityType.SpecificEvent ? request.EventId : null,
            DiscountType = request.DiscountType,
            Value = request.Value,
            ValidFrom = request.ValidFrom,
            ExpiresAt = request.ExpiresAt,
            IsActive = true
        };
        db.Discounts.Add(discount);

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Discount.Create", "Discount", discount.Id, success: true);

        await db.SaveChangesAsync(ct);

        return ToDto(discount);
    }

    /// <summary>Maps an entity to its DTO shape (used by several handlers here).</summary>
    internal static DiscountDto ToDto(Discount d, int usageCount = 0, long totalSaved = 0, string? eventName = null) =>
        new(d.Id, d.Code, d.ScopeType, d.Applicability, d.EventId, eventName,
            d.DiscountType, d.Value, d.ValidFrom, d.ExpiresAt, d.IsActive,
            usageCount, totalSaved);
}

/// <summary>Lists discounts of the tenant (paginated by caller).</summary>
public sealed record ListDiscountsQuery : IQuery<List<DiscountDto>>, IAdminRequest;

/// <summary>Returns all non-deleted discounts ordered by newest first.</summary>
public sealed class ListDiscountsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListDiscountsQuery, List<DiscountDto>>
{
    /// <inheritdoc />
    public async Task<List<DiscountDto>> Handle(ListDiscountsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var discounts = await db.Discounts
            .AsNoTracking()
            .Where(d => d.BotInstanceId == botId && d.DeletedAt == null)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync(ct);

        var discountIds = discounts.Select(d => d.Id).ToList();

        var redemptionStats = await db.DiscountRedemptions
            .AsNoTracking()
            .Where(r => discountIds.Contains(r.DiscountId))
            .GroupBy(r => r.DiscountId)
            .Select(g => new { DiscountId = g.Key, Count = g.Count(), Total = g.Sum(r => r.Amount) })
            .ToListAsync(ct);

        var statsMap = redemptionStats.ToDictionary(r => r.DiscountId, r => (r.Count, r.Total));

        // Resolve event names for specific-event discounts
        var eventIds = discounts.Where(d => d.EventId.HasValue).Select(d => d.EventId!.Value).Distinct().ToList();
        var eventNames = await db.Events
            .AsNoTracking()
            .Where(e => eventIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.Name, ct);

        return discounts.Select(d =>
        {
            statsMap.TryGetValue(d.Id, out var stats);
            var eventName = d.EventId.HasValue && eventNames.TryGetValue(d.EventId.Value, out var name) ? name : null;
            return CreateDiscountHandler.ToDto(d, stats.Count, stats.Total, eventName);
        }).ToList();
    }
}

/// <summary>Disables a discount. Existing invoice snapshots stay immutable (spec §8.3).</summary>
public sealed record DisableDiscountCommand(Guid DiscountId) : ICommand, IAdminRequest;

/// <summary>Sets IsActive=false idempotently.</summary>
public sealed class DisableDiscountHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<DisableDiscountCommand>
{
    /// <inheritdoc />
    public async Task Handle(DisableDiscountCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var discount = await db.Discounts
            .FirstOrDefaultAsync(d => d.Id == request.DiscountId && d.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(Discount), request.DiscountId);

        if (!discount.IsActive)
        {
            return;
        }

        discount.IsActive = false;

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Discount.Disable", "Discount", discount.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Hard-deletes a discount code and its redemptions.</summary>
public sealed record DeleteDiscountCommand(Guid DiscountId) : ICommand, IAdminRequest;

/// <summary>Removes the discount and all linked redemptions.</summary>
public sealed class DeleteDiscountHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<DeleteDiscountCommand>
{
    public async Task Handle(DeleteDiscountCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var discount = await db.Discounts
            .FirstOrDefaultAsync(d => d.Id == request.DiscountId && d.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(Discount), request.DiscountId);

        // Remove redemptions first
        var redemptions = await db.DiscountRedemptions
            .Where(r => r.DiscountId == discount.Id)
            .ToListAsync(ct);
        db.DiscountRedemptions.RemoveRange(redemptions);

        db.Discounts.Remove(discount);

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Discount.Delete", "Discount", discount.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}

