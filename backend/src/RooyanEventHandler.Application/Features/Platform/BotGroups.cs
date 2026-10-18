using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Contracts.Platform;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Platform;

// ─── Overview (owner bot "مجموعه‌ها") ──────────────────────────────────────

/// <summary>
/// Lists every customer group: admin bot + its paired client bot, with the
/// ADMIN row's current subscription (plan, window) and period usage counts.
/// Events are stored under the admin bot instance; registrations under the
/// user-side bot — usage counts cover both ids.
/// </summary>
public sealed record GetBotGroupsOverviewQuery : IQuery<List<BotGroupOverviewDto>>;

public sealed class GetBotGroupsOverviewHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<GetBotGroupsOverviewQuery, List<BotGroupOverviewDto>>
{
    public async Task<List<BotGroupOverviewDto>> Handle(GetBotGroupsOverviewQuery request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        var now = DateTimeOffset.UtcNow;

        var admins = await db.BotInstances
            .AsNoTracking()
            .Where(b => b.AdminBotInstanceId == null && b.DeletedAt == null)
            .OrderByDescending(b => b.CreatedAt)
            .Select(b => new
            {
                b.Id,
                b.Name,
                b.BotUsername,
                b.Status,
                b.CreatedAt,
                CustomerUsername = b.Customer != null ? b.Customer.Username : null
            })
            .ToListAsync(ct);

        var clientIds = admins.Select(a => a.Id).ToList();
        var clients = await db.BotInstances
            .AsNoTracking()
            .Where(b => b.AdminBotInstanceId != null && clientIds.Contains(b.AdminBotInstanceId.Value) && b.DeletedAt == null)
            .ToListAsync(ct);

        var results = new List<BotGroupOverviewDto>();

        foreach (var admin in admins)
        {
            var client = clients.FirstOrDefault(c => c.AdminBotInstanceId == admin.Id);
            var botIds = new List<Guid>();
            botIds.Add(admin.Id);
            if (client is not null)
            {
                botIds.Add(client.Id);
            }

            var sub = await db.Subscriptions
                .AsNoTracking()
                .Where(s => s.BotInstanceId == admin.Id &&
                            s.StartsAt <= now && s.GraceEndsAt > now &&
                            (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod))
                .OrderByDescending(s => s.EndsAt)
                .Select(s => new { s.StartsAt, s.EndsAt, s.Status, PlanName = s.Plan!.Name, PlanCode = s.Plan!.Code })
                .FirstOrDefaultAsync(ct);

            long periodEvents = 0;
            long periodParticipants = 0;

            if (sub is not null)
            {
                periodEvents = await db.Events
                    .AsNoTracking()
                    .Where(e => botIds.Contains(e.BotInstanceId) &&
                                e.CreatedAt >= sub.StartsAt &&
                                e.DeletedAt == null)
                    .LongCountAsync(ct);

                periodParticipants = await db.Registrations
                    .AsNoTracking()
                    .Where(r => botIds.Contains(r.BotInstanceId) &&
                                r.Status == RegistrationStatus.Confirmed &&
                                r.CreatedAt >= sub.StartsAt)
                    .SumAsync(r => (long?)r.ParticipantCount, ct) ?? 0;
            }

            // Plan display name mirrors the current (or expired) subscription so
            // "PlanEnded" groups still render what they were on.
            string? planName = null;
            string? planCode = null;
            DateTimeOffset? startsAt = null;
            DateTimeOffset? endsAt = null;
            SubscriptionStatus? subStatus = null;

            if (sub is not null)
            {
                planName = sub.PlanName;
                planCode = sub.PlanCode;
                startsAt = sub.StartsAt;
                endsAt = sub.EndsAt;
                subStatus = sub.Status;
            }
            else
            {
                var latestAny = await db.Subscriptions
                    .AsNoTracking()
                    .Where(s => s.BotInstanceId == admin.Id)
                    .OrderByDescending(s => s.EndsAt)
                    .Select(s => new { s.Plan!.Name, s.Plan.Code, s.Status })
                    .FirstOrDefaultAsync(ct);
                if (latestAny is not null)
                {
                    planName = latestAny.Name;
                    planCode = latestAny.Code;
                    subStatus = latestAny.Status;
                }
            }

            results.Add(new BotGroupOverviewDto(
                AdminBotId: admin.Id,
                AdminBotUsername: admin.BotUsername,
                AdminBotStatus: admin.Status,
                ClientBotId: client?.Id,
                ClientBotUsername: client?.BotUsername,
                ClientBotStatus: client?.Status,
                CustomerUsername: admin.CustomerUsername ?? admin.Name ?? "بدون نام",
                PlanName: planName,
                PlanCode: planCode,
                SubscriptionStatus: subStatus,
                SubscriptionStartsAt: startsAt,
                SubscriptionEndsAt: endsAt,
                PeriodEventsHeld: periodEvents,
                PeriodConfirmedParticipants: periodParticipants));
        }

        return results;
    }
}

// ─── Quota adjustment (owner bot "افزایش/کاهش اشتراک") ────────────────────

/// <summary>
/// Applies signed quota adjustments to the ADMIN bot's current subscription.
/// Never lets an extra go below zero (negative deltas are clamped — decrease
/// can only shave off previously added extras, never the plan's base window).
/// Extra days physically shift EndsAt/GraceEndsAt.
/// </summary>
public sealed record AdjustSubscriptionQuotaCommand(
    Guid BotInstanceId, long DaysDelta, long EventsDelta, long ParticipantsDelta)
    : ICommand<SubscriptionQuotaDto>;

public sealed class AdjustSubscriptionQuotaHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<AdjustSubscriptionQuotaCommand, SubscriptionQuotaDto>
{
    public async Task<SubscriptionQuotaDto> Handle(AdjustSubscriptionQuotaCommand request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        var sub = await db.Subscriptions
            .Where(s => s.BotInstanceId == request.BotInstanceId &&
                        (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod) &&
                        s.DeletedAt == null)
            .OrderByDescending(s => s.EndsAt)
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("CurrentSubscription", request.BotInstanceId);

        // Negative deltas may only shave what was previously added — the plan's
        // own base stays intact.
        var daysEff = ClampExtra(sub.ExtraDays, request.DaysDelta);
        var eventsEff = ClampExtra(sub.ExtraEvents, request.EventsDelta);
        var participantsEff = ClampExtra(sub.ExtraParticipants, request.ParticipantsDelta);

        if (daysEff != sub.ExtraDays)
        {
            var shift = daysEff - sub.ExtraDays;
            sub.EndsAt = sub.EndsAt.AddDays(shift);
            sub.GraceEndsAt = sub.GraceEndsAt.AddDays(shift);
        }
        sub.ExtraDays = daysEff;
        sub.ExtraEvents = eventsEff;
        sub.ExtraParticipants = participantsEff;

        AuditWriter.Add(db, now.UtcNow, sub.BotInstanceId, ctx.ActorType, ctx.ActorId,
            "Platform.AdjustSubscriptionQuota", "Subscription", sub.Id, success: true,
            metadata: new { Days = daysEff, Events = eventsEff, Participants = participantsEff });

        await db.SaveChangesAsync(ct);

        return new SubscriptionQuotaDto(sub.ExtraDays, sub.ExtraEvents, sub.ExtraParticipants,
            sub.EndsAt, sub.GraceEndsAt);
    }

    /// <summary>current + delta clamped to ≥ 0 (int-safe).</summary>
    private static int ClampExtra(int current, long delta)
    {
        var target = current + delta;
        return (int)Math.Clamp(target, 0, int.MaxValue - 1);
    }
}
