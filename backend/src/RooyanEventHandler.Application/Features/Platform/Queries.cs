using RooyanEventHandler.Application.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Contracts.Platform;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Platform;

/// <summary>One plan with its feature switches/limits (admin inspection view).</summary>
public sealed record PlanWithFeaturesDto(
    Guid Id,
    string Name,
    string Code,
    long PriceRial,
    int BillingPeriodDays,
    PlanType Type,
    bool IsActive,
    IReadOnlyList<PlanFeatureDto> Features);

/// <summary>Lists every plan incl. features — lets the owner verify seeded data.</summary>
public sealed record ListPlansWithFeaturesQuery : IQuery<List<PlanWithFeaturesDto>>;

/// <summary>Returns plans ordered by type then code.</summary>
public sealed class ListPlansWithFeaturesHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListPlansWithFeaturesQuery, List<PlanWithFeaturesDto>>
{
    /// <inheritdoc />
    public async Task<List<PlanWithFeaturesDto>> Handle(ListPlansWithFeaturesQuery request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        var plans = await db.Plans
            .AsNoTracking()
            .Include(p => p.Features)
            .OrderBy(p => p.Type).ThenBy(p => p.Code)
            .ToListAsync(ct);

        return plans.Select(p => new PlanWithFeaturesDto(
            p.Id, p.Name, p.Code, p.PriceRial, p.BillingPeriodDays, p.Type, p.IsActive,
            p.Features
                .OrderBy(f => f.FeatureKey)
                .Select(f => new PlanFeatureDto(f.Id, f.FeatureKey, f.IsEnabled, f.LimitValue))
                .ToList())).ToList();
    }
}

/// <summary>Lists subscription history across all bots (newest first) for owner inspection.</summary>
public sealed record ListSubscriptionsQuery : IQuery<List<SubscriptionDto>>;

/// <summary>Projects subscriptions with their plan names.</summary>
public sealed class ListSubscriptionsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListSubscriptionsQuery, List<SubscriptionDto>>
{
    /// <inheritdoc />
    public async Task<List<SubscriptionDto>> Handle(ListSubscriptionsQuery request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        return await db.Subscriptions
            .AsNoTracking()
            .OrderByDescending(s => s.CreatedAt)
            .Take(200)
            .Select(s => new SubscriptionDto(
                s.Id, s.BotInstanceId, s.Plan!.Name,
                s.Status, s.StartsAt, s.EndsAt, s.GraceEndsAt))
            .ToListAsync(ct);
    }
}

/// <summary>Lists platform admin accounts (usernames only — never hashes) for verification.</summary>
public sealed record ListPlatformAdminsQuery : IQuery<List<PlatformAdminDto>>;

/// <summary>Admin account summary without sensitive material.</summary>
public sealed record PlatformAdminDto(Guid Id, string Username, bool IsActive, DateTimeOffset CreatedAt);

/// <summary>Returns platform admin accounts ordered by creation.</summary>
public sealed class ListPlatformAdminsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListPlatformAdminsQuery, List<PlatformAdminDto>>
{
    /// <inheritdoc />
    public async Task<List<PlatformAdminDto>> Handle(ListPlatformAdminsQuery request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        return await db.PlatformAdminUsers
            .AsNoTracking()
            .OrderBy(u => u.CreatedAt)
            .Select(u => new PlatformAdminDto(u.Id, u.Username, u.IsActive, u.CreatedAt))
            .ToListAsync(ct);
    }
}

