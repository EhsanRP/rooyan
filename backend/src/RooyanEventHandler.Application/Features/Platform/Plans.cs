using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Contracts.Platform;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Platform;

/// <summary>Creates a plan (Free/Trial/Paid — owner decision, spec §17).</summary>
public sealed record CreatePlanCommand : ICommand<PlanDto>
{
    /// <summary>Display name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Unique code.</summary>
    public string Code { get; init; } = string.Empty;

    /// <summary>Price per period (Rial).</summary>
    public long PriceRial { get; init; }

    /// <summary>Billing period days (trial duration for Trial plans).</summary>
    public int BillingPeriodDays { get; init; }

    /// <summary>Plan kind.</summary>
    public PlanType Type { get; init; }
}

/// <summary>Validates plan creation.</summary>
public sealed class CreatePlanValidator : AbstractValidator<CreatePlanCommand>
{
    /// <summary>Builds the rule set.</summary>
    public CreatePlanValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Code).NotEmpty().MaximumLength(30);
        RuleFor(x => x.PriceRial).GreaterThanOrEqualTo(0);
        RuleFor(x => x.BillingPeriodDays).InclusiveBetween(1, 3650);
    }
}

/// <summary>Handles plan creation with unique-code enforcement. Free/Trial prices are forced to zero.</summary>
public sealed class CreatePlanHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<CreatePlanCommand, PlanDto>
{
    /// <inheritdoc />
    public async Task<PlanDto> Handle(CreatePlanCommand request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        var code = request.Code.Trim().ToUpperInvariant();
        var exists = await db.Plans.AnyAsync(p => p.Code == code && p.DeletedAt == null, ct);
        if (exists)
        {
            throw new ConflictException("DuplicateCode", "Plan code already exists.");
        }

        var plan = new Plan
        {
            Name = request.Name.Trim(),
            Code = code,
            PriceRial = request.Type == PlanType.Paid ? request.PriceRial : 0,
            BillingPeriodDays = request.BillingPeriodDays,
            Type = request.Type,
            IsActive = true
        };
        db.Plans.Add(plan);

        AuditWriter.Add(db, now.UtcNow, null, ctx.ActorType, ctx.ActorId,
            "Platform.CreatePlan", "Plan", plan.Id, success: true);

        await db.SaveChangesAsync(ct);

        return new PlanDto(plan.Id, plan.Name, plan.Code, plan.PriceRial,
            plan.BillingPeriodDays, plan.Type, plan.IsActive);
    }
}

/// <summary>Edits price/period/active state of a plan (spec §14 PATCH /api/platform/plans/{id}).</summary>
public sealed record UpdatePlanCommand : ICommand
{
    /// <summary>Target plan.</summary>
    public Guid PlanId { get; init; }

    /// <summary>New name (null = unchanged).</summary>
    public string? Name { get; init; }

    /// <summary>New price (null = unchanged).</summary>
    public long? PriceRial { get; init; }

    /// <summary>New period days (null = unchanged).</summary>
    public int? BillingPeriodDays { get; init; }

    /// <summary>Active switch.</summary>
    public bool? IsActive { get; init; }
}

/// <summary>Applies plan edits. Existing subscriptions keep their snapshots via their own rows.</summary>
public sealed class UpdatePlanHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<UpdatePlanCommand>
{
    /// <inheritdoc />
    public async Task Handle(UpdatePlanCommand request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        var plan = await db.Plans.FirstOrDefaultAsync(p => p.Id == request.PlanId, ct)
                   ?? throw new NotFoundException(nameof(Plan), request.PlanId);

        if (request.Name is not null) plan.Name = request.Name.Trim();
        if (request.PriceRial is not null && plan.Type == PlanType.Paid) plan.PriceRial = request.PriceRial.Value;
        if (request.BillingPeriodDays is { } days && days > 0) plan.BillingPeriodDays = days;
        if (request.IsActive is { } active) plan.IsActive = active;

        AuditWriter.Add(db, now.UtcNow, null, ctx.ActorType, ctx.ActorId,
            "Platform.UpdatePlan", "Plan", plan.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Sets one feature's enabled state / numeric limit (spec §14 PATCH …/features/{key}).</summary>
public sealed record SetPlanFeatureCommand : ICommand
{
    /// <summary>Owning plan.</summary>
    public Guid PlanId { get; init; }

    /// <summary>Feature key from <see cref="FeatureKeys"/> or trial keys.</summary>
    public string FeatureKey { get; init; } = string.Empty;

    /// <summary>Master switch.</summary>
    public bool IsEnabled { get; init; }

    /// <summary>Numeric limit when countable; null = unlimited.</summary>
    public long? LimitValue { get; init; }
}

/// <summary>Upserts a PlanFeature row (owner has FULL control over every feature incl. Free/Trial plans).</summary>
public sealed class SetPlanFeatureHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<SetPlanFeatureCommand>
{
    /// <inheritdoc />
    public async Task Handle(SetPlanFeatureCommand request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        _ = await db.Plans.FirstOrDefaultAsync(p => p.Id == request.PlanId, ct)
            ?? throw new NotFoundException(nameof(Plan), request.PlanId);

        var feature = await db.PlanFeatures
            .FirstOrDefaultAsync(f => f.PlanId == request.PlanId && f.FeatureKey == request.FeatureKey, ct);

        if (feature is null)
        {
            feature = new PlanFeature
            {
                PlanId = request.PlanId,
                FeatureKey = request.FeatureKey
            };
            db.PlanFeatures.Add(feature);
        }

        feature.IsEnabled = request.IsEnabled;
        feature.LimitValue = request.LimitValue;

        AuditWriter.Add(db, now.UtcNow, null, ctx.ActorType, ctx.ActorId,
            "Platform.SetPlanFeature", "PlanFeature", $"{request.PlanId}:{request.FeatureKey}", success: true);

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Creates/renews a subscription (spec §14 POST /api/platform/subscriptions).</summary>
public sealed record CreateSubscriptionCommand : ICommand<SubscriptionDto>
{
    /// <summary>Target bot.</summary>
    public Guid BotInstanceId { get; set; }

    /// <summary>Plan code to subscribe to.</summary>
    public string PlanCode { get; set; } = string.Empty;

    /// <summary>Custom start moment (defaults to now).</summary>
    public DateTimeOffset? StartsAt { get; set; }
}

/// <summary>
/// Creates a NEW subscription row and expires any current one (history retained,
/// spec §5.1/§18). Renewal is simply creating another subscription.
/// </summary>
public sealed class CreateSubscriptionHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<CreateSubscriptionCommand, SubscriptionDto>
{
    /// <inheritdoc />
    public async Task<SubscriptionDto> Handle(CreateSubscriptionCommand request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        var bot = await db.BotInstances.FirstOrDefaultAsync(b => b.Id == request.BotInstanceId, ct)
                  ?? throw new NotFoundException(nameof(BotInstance), request.BotInstanceId);

        var plan = await db.Plans
            .FirstOrDefaultAsync(p => p.Code == request.PlanCode.Trim().ToUpperInvariant() && p.IsActive, ct)
            ?? throw new NotFoundException(nameof(Plan), request.PlanCode);

        // Close out the current subscription row(s).
        var current = await db.Subscriptions
            .Where(s => s.BotInstanceId == bot.Id &&
                        (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod))
            .ToListAsync(ct);
        foreach (var sub in current)
        {
            sub.Status = SubscriptionStatus.Expired;
            sub.EndsAt = now.UtcNow;
        }

        var startsAt = request.StartsAt ?? now.UtcNow;
        var subscription = new Subscription
        {
            BotInstanceId = bot.Id,
            PlanId = plan.Id,
            Status = SubscriptionStatus.Active,
            StartsAt = startsAt,
            EndsAt = startsAt.AddDays(plan.BillingPeriodDays),
            GraceEndsAt = plan.Type == PlanType.Paid
                ? startsAt.AddDays(plan.BillingPeriodDays + 3)
                : startsAt.AddDays(plan.BillingPeriodDays)
        };
        db.Subscriptions.Add(subscription);

        bot.Status = BotInstanceStatus.Active; // renewal reactivates (spec §18)

        // Paired client bots live off the admin's subscription lifecycle
        // (provisioning gave each its own row, and the lifecycle worker deactivates
        // EACH bot whose OWN row expires). Renewing the admin must therefore
        // re-sync every paired client: close its stale row, mirror the new
        // subscription window, and clear the deactivated flag — otherwise a
        // renewed group stays half-red (admin green, client red).
        var clients = await db.BotInstances
            .Where(b => b.AdminBotInstanceId == bot.Id && b.DeletedAt == null)
            .ToListAsync(ct);

        foreach (var client in clients)
        {
            var clientCurrent = await db.Subscriptions
                .Where(s => s.BotInstanceId == client.Id &&
                            (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod))
                .ToListAsync(ct);
            foreach (var clientSub in clientCurrent)
            {
                clientSub.Status = SubscriptionStatus.Expired;
                clientSub.EndsAt = now.UtcNow;
            }

            db.Subscriptions.Add(new Subscription
            {
                BotInstanceId = client.Id,
                PlanId = plan.Id,
                Status = SubscriptionStatus.Active,
                StartsAt = subscription.StartsAt,
                EndsAt = subscription.EndsAt,
                GraceEndsAt = subscription.GraceEndsAt
            });

            client.Status = BotInstanceStatus.Active;

            AuditWriter.Add(db, now.UtcNow, client.Id, ctx.ActorType, ctx.ActorId,
                "Platform.CreateSubscription.SyncClient", "Subscription", subscription.Id, success: true);
        }

        AuditWriter.Add(db, now.UtcNow, bot.Id, ctx.ActorType, ctx.ActorId,
            "Platform.CreateSubscription", "Subscription", subscription.Id, success: true);

        await db.SaveChangesAsync(ct);

        return new SubscriptionDto(subscription.Id, subscription.BotInstanceId,
            plan.Name, subscription.Status, subscription.StartsAt, subscription.EndsAt, subscription.GraceEndsAt);
    }
}
