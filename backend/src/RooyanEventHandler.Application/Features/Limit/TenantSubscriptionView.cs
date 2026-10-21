using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Contracts.Platform;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Limit;

/// <summary>Data for the admin-bot "💳 subscription" menu card (G4, spec ask 2026-10-19).</summary>
public sealed record GetTenantSubscriptionQuery : IQuery<TenantSubscriptionDto>;

/// <summary>
/// Builds the card for the CALLING tenant bot: plan, lifecycle status, and
/// usage/limit pairs. Counting mirrors the owner-bot overview (BotGroups):
/// period rows = created within the current subscription window, participants
/// = confirmed slots of that window, usage rows span the admin bot AND its
/// linked client bots. Limits come from <see cref="IFeatureLimitService"/>
/// (plan cap + owner extras); null limit = inactive → client shows "unlimited".
/// </summary>
public sealed class GetTenantSubscriptionHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IFeatureLimitService features) : IRequestHandler<GetTenantSubscriptionQuery, TenantSubscriptionDto>
{
    /// <inheritdoc />
    public async Task<TenantSubscriptionDto> Handle(GetTenantSubscriptionQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        // The subscription + plan caps live on the ADMIN bot; when a client bot
        // asks, resolve up so the card shows the tenant reality.
        var bot = await db.BotInstances.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == botId && b.DeletedAt == null, ct);
        var adminBotId = bot?.AdminBotInstanceId ?? botId;

        var tenantBotIds = await db.BotInstances
            .AsNoTracking()
            .Where(b => b.Id == adminBotId || b.AdminBotInstanceId == adminBotId)
            .Select(b => b.Id)
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var sub = await db.Subscriptions
            .AsNoTracking()
            .Where(s => tenantBotIds.Contains(s.BotInstanceId))
            .OrderByDescending(s => s.EndsAt)
            .Select(s => new { s.Status, s.StartsAt, s.EndsAt, s.GraceEndsAt, PlanName = s.Plan!.Name, PlanCode = s.Plan!.Code })
            .FirstOrDefaultAsync(ct);

        string status;
        string? planName = null;
        string? planCode = null;
        DateTimeOffset? endsAt = null;
        DateTimeOffset? graceEndsAt = null;
        long? maxEventsThisPeriod = null;
        long? maxActiveEvents = null;
        long? maxTotalEvents = null;
        long? maxParticipantsThisPeriod = null;

        if (sub is null)
        {
            status = "بدون اشتراک";
        }
        else
        {
            planName = sub.PlanName;
            planCode = sub.PlanCode;
            endsAt = sub.EndsAt;
            graceEndsAt = sub.GraceEndsAt;

            var usable = sub.StartsAt <= now && sub.GraceEndsAt > now &&
                         sub.Status is SubscriptionStatus.Active or SubscriptionStatus.GracePeriod;
            status = !usable ? "منقضی"
                : sub.Status == SubscriptionStatus.Active ? "فعال"
                : "لطف";

            // Caps resolve ONLY against a usable subscription — expired plans
            // must not show stale values as capacities.
            if (usable)
            {
                maxEventsThisPeriod = await EffectiveAsync(adminBotId, FeatureKeys.MaxEventsPerPeriod, ct);
                maxActiveEvents = await EffectiveAsync(adminBotId, FeatureKeys.MaxActiveEvents, ct);
                maxTotalEvents = await EffectiveAsync(adminBotId, FeatureKeys.MaxTotalEvents, ct);
                maxParticipantsThisPeriod = await EffectiveAsync(adminBotId, FeatureKeys.MaxTotalParticipants, ct);
            }
        }

        DateTimeOffset? periodStart = null;
        if (sub is { } usableSub && usableSub.StartsAt <= now && usableSub.GraceEndsAt > now &&
            usableSub.Status is SubscriptionStatus.Active or SubscriptionStatus.GracePeriod)
        {
            periodStart = usableSub.StartsAt;
        }

        var totalEvents = await db.Events.AsNoTracking()
            .Where(e => tenantBotIds.Contains(e.BotInstanceId))
            .LongCountAsync(ct);
        var activeEvents = await db.Events.AsNoTracking()
            .Where(e => tenantBotIds.Contains(e.BotInstanceId) && e.Status == EventStatus.Active)
            .LongCountAsync(ct);
        var eventsHeldThisPeriod = periodStart is { } ps
            ? await db.Events.AsNoTracking()
                .Where(e => tenantBotIds.Contains(e.BotInstanceId) && e.CreatedAt >= ps)
                .LongCountAsync(ct)
            : 0;
        var participantsUsedThisPeriod = periodStart is { } ps2
            ? await db.Registrations.AsNoTracking()
                .Where(r => tenantBotIds.Contains(r.BotInstanceId) &&
                            r.Status == RegistrationStatus.Confirmed &&
                            r.CreatedAt >= ps2)
                .SumAsync(r => (long?)r.ParticipantCount, ct) ?? 0
            : 0;

        return new TenantSubscriptionDto(
            planName, planCode, status, endsAt, graceEndsAt,
            eventsHeldThisPeriod, maxEventsThisPeriod,
            activeEvents, maxActiveEvents,
            totalEvents, maxTotalEvents,
            participantsUsedThisPeriod, maxParticipantsThisPeriod);
    }

    /// <summary>Effective cap (plan value + owner extras); null when inactive/unlimited.</summary>
    private async Task<long?> EffectiveAsync(Guid botId, string featureKey, CancellationToken ct)
    {
        var limit = await features.GetAsync(botId, featureKey, ct);
        return limit.IsEnabled ? limit.LimitValue : null;
    }
}
