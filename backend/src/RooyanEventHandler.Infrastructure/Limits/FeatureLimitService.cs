using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Platform;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Infrastructure.Limits;

/// <summary>
/// Plan-limit resolution against the tenant's current subscription (spec §17–18).
/// Limitations are dormant by default: a disabled/missing feature imposes NO
/// restriction. Subscription lifecycle (Active → GracePeriod → Expired) is
/// transitioned by <c>SubscriptionLifecycleWorker</c>; reads stay open in every
/// state, writes are gated via <c>EnsureCanCreateEventAsync</c> /
/// <c>EnsureBotWritableAsync</c>.
/// </summary>
public sealed class FeatureLimitService(IAppDbContext db, PlanEnforcementOptions enforcement) : IFeatureLimitService
{
    /// <inheritdoc />
    public async Task<FeatureLimit> GetAsync(Guid botInstanceId, string featureKey, CancellationToken cancellationToken = default)
    {
        var row = await CurrentFeatureRowAsync(botInstanceId, featureKey, cancellationToken);

        var effectiveLimit = row?.LimitValue;

        // Owner-managed quota adjustments extend the two period-scoped caps
        // (owner-bot "increase/decrease subscription" lives on the admin row).
        if (row is { IsEnabled: true } && effectiveLimit is not null)
        {
            var extras = await CurrentExtrasAsync(botInstanceId, cancellationToken);
            var extra = featureKey switch
            {
                FeatureKeys.MaxEventsPerPeriod => extras.ExtraEvents,
                FeatureKeys.MaxTotalParticipants => extras.ExtraParticipants,
                _ => 0
            };
            if (extra > 0)
            {
                effectiveLimit = Math.Min(long.MaxValue, effectiveLimit.Value + extra);
            }
        }

        return row is null ? new FeatureLimit(false, null) : new FeatureLimit(row.IsEnabled, effectiveLimit);
    }

    /// <inheritdoc />
    public async Task EnsureWithinLimitAsync(
        Guid botInstanceId, string featureKey, long currentUsage, CancellationToken cancellationToken = default)
    {
        // Master switch OFF = numeric caps are dormant too (single-flip release).
        if (!enforcement.EnforcementEnabled)
        {
            return;
        }

        var limit = await GetAsync(botInstanceId, featureKey, cancellationToken);

        // Owner decision (limitations dormant by default): a DISABLED numeric
        // limitation imposes NO restriction. Enforcement happens only when the
        // owner activates the limitation AND sets an amount.
        if (!limit.IsEnabled)
        {
            return;
        }

        if (limit.LimitValue is { } max && currentUsage >= max)
        {
            throw new BusinessRuleException("PlanLimitExceeded", $"Plan limit reached for '{featureKey}' (max {max}).");
        }
    }

    /// <inheritdoc />
    public async Task<DateTimeOffset?> GetCurrentPeriodStartAsync(Guid botInstanceId, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        var sub = await db.Subscriptions
            .AsNoTracking()
            .Where(s => s.BotInstanceId == botInstanceId &&
                        s.StartsAt <= now && s.GraceEndsAt > now &&
                        (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod))
            .OrderByDescending(s => s.EndsAt)
            .FirstOrDefaultAsync(cancellationToken);

        return sub?.StartsAt;
    }

    /// <inheritdoc />
    public async Task<SubscriptionAccess> GetSubscriptionAccessAsync(Guid botInstanceId, CancellationToken cancellationToken = default)
    {
        // Dormant compat: tenants that never had a subscription stay unrestricted.
        if (!await db.Subscriptions.AnyAsync(s => s.BotInstanceId == botInstanceId, cancellationToken))
        {
            return SubscriptionAccess.Active;
        }

        var now = DateTimeOffset.UtcNow;

        var sub = await db.Subscriptions
            .AsNoTracking()
            .Where(s => s.BotInstanceId == botInstanceId &&
                        s.StartsAt <= now && s.GraceEndsAt > now &&
                        (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod))
            .OrderByDescending(s => s.EndsAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (sub is null)
        {
            return SubscriptionAccess.ExpiredOrNone;
        }

        return sub.Status == SubscriptionStatus.Active && sub.EndsAt > now
            ? SubscriptionAccess.Active
            : SubscriptionAccess.GracePeriod;
    }

    /// <inheritdoc />
    public async Task EnsureCanCreateEventAsync(Guid botInstanceId, CancellationToken cancellationToken = default)
    {
        // Master switch OFF = exactly the old behavior (no gating at all).
        if (!enforcement.EnforcementEnabled)
        {
            return;
        }

        await EnsureBotWritableAsync(botInstanceId, cancellationToken);

        if (await GetSubscriptionAccessAsync(botInstanceId, cancellationToken) == SubscriptionAccess.GracePeriod)
        {
            throw new BusinessRuleException("SubscriptionGracePeriod",
                "Subscription grace period: existing data is readable but creating new events is blocked until renewal.");
        }
    }

    /// <inheritdoc />
    public async Task EnsureBotWritableAsync(Guid botInstanceId, CancellationToken cancellationToken = default)
    {
        // Master switch OFF = exactly the old behavior (no gating at all).
        if (!enforcement.EnforcementEnabled)
        {
            return;
        }

        var code = await GetWriteBlockCodeAsync(botInstanceId, forCreate: false, cancellationToken);
        if (code is not null)
        {
            throw new BusinessRuleException(code, WriteBlockMessage(code));
        }
    }

    /// <inheritdoc />
    public async Task<string?> GetWriteBlockCodeAsync(Guid botInstanceId, bool forCreate, CancellationToken cancellationToken = default)
    {
        if (!enforcement.EnforcementEnabled)
        {
            return null;
        }

        var bot = await db.BotInstances
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == botInstanceId && b.DeletedAt == null, cancellationToken);

        if (bot is not null && bot.Status == BotInstanceStatus.Deactivated)
        {
            return "BotDeactivated";
        }

        var access = await GetSubscriptionAccessAsync(botInstanceId, cancellationToken);
        return access switch
        {
            SubscriptionAccess.GracePeriod when forCreate => "SubscriptionGracePeriod",
            SubscriptionAccess.ExpiredOrNone
                when await db.Subscriptions.AnyAsync(s => s.BotInstanceId == botInstanceId, cancellationToken)
                => "SubscriptionExpired",
            _ => null
        };
    }

    private static string WriteBlockMessage(string code) => code switch
    {
        "BotDeactivated" => "This bot is deactivated. Renew the subscription to reactivate it.",
        "SubscriptionGracePeriod" => "Subscription grace period: existing data is readable but creating new events is blocked until renewal.",
        _ => "Subscription expired: the bot is read-only until the subscription is renewed. Data is retained."
    };

    private async Task<PlanFeature?> CurrentFeatureRowAsync(
        Guid botInstanceId, string featureKey, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;

        return await db.Subscriptions
            .AsNoTracking()
            .Where(s => s.BotInstanceId == botInstanceId &&
                        s.StartsAt <= now && s.GraceEndsAt > now &&
                        (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod))
            .OrderByDescending(s => s.EndsAt)
            .SelectMany(s => s.Plan!.Features.Where(f => f.FeatureKey == featureKey))
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Owner-managed quota adjustments of the tenant's current subscription.</summary>
    /// <param name="botInstanceId">Tenant.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    private async Task<(int ExtraDays, int ExtraEvents, int ExtraParticipants)> CurrentExtrasAsync(
        Guid botInstanceId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;

        var extras = await db.Subscriptions
            .AsNoTracking()
            .Where(s => s.BotInstanceId == botInstanceId &&
                        s.StartsAt <= now && s.GraceEndsAt > now &&
                        (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod))
            .OrderByDescending(s => s.EndsAt)
            .Select(s => new { s.ExtraDays, s.ExtraEvents, s.ExtraParticipants })
            .FirstOrDefaultAsync(cancellationToken);

        return extras is null ? (0, 0, 0) : (extras.ExtraDays, extras.ExtraEvents, extras.ExtraParticipants);
    }

    /// <inheritdoc />
    public async Task EnsureRegistrationAllowedAsync(Guid botInstanceId, CancellationToken cancellationToken = default)
    {
        // Registration flow keeps working for ongoing events even after the
        // subscription expired — ONLY the owner's manual kill-switch stops it.
        if (!enforcement.EnforcementEnabled)
        {
            // G2 (owner decision 2026-10-19): this single gate is intentionally
            // NOT governed by the numeric-enforcement master switch — the
            // platform toggle Registrations.AfterExpiry must stay operable even
            // while Change 3 is dormant. BotDeactivated below also applies
            // unconditionally (test plan F2: "deactivated → always closed").
            await EnsureRegistrationAfterExpiryAsync(botInstanceId, cancellationToken);

            var bot = await db.BotInstances
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.Id == botInstanceId && b.DeletedAt == null, cancellationToken);
            if (bot is not null && bot.Status == BotInstanceStatus.Deactivated)
            {
                throw new BusinessRuleException("BotDeactivated", WriteBlockMessage("BotDeactivated"));
            }
            return;
        }

        var enabledBot = await db.BotInstances
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == botInstanceId && b.DeletedAt == null, cancellationToken);

        if (enabledBot is not null && enabledBot.Status == BotInstanceStatus.Deactivated)
        {
            throw new BusinessRuleException("BotDeactivated", WriteBlockMessage("BotDeactivated"));
        }

        await EnsureRegistrationAfterExpiryAsync(botInstanceId, cancellationToken);
    }

    /// <summary>
    /// G2: registrations after a FULL subscription expiry are controlled by the
    /// platform toggle <c>Registrations.AfterExpiry</c> ("allowed"/"blocked",
    /// default "blocked" — decision 3). Grace period stays open ALWAYS
    /// (decision 1); a tenant without ANY subscription row is Active by
    /// <see cref="GetSubscriptionAccessAsync"/> and therefore unaffected.
    /// </summary>
    private async Task EnsureRegistrationAfterExpiryAsync(
        Guid botInstanceId, CancellationToken cancellationToken)
    {
        var access = await GetSubscriptionAccessAsync(botInstanceId, cancellationToken);
        if (access != SubscriptionAccess.ExpiredOrNone)
        {
            return; // Active or GracePeriod — always open.
        }

        var value = await db.PlatformSettings.AsNoTracking()
            .Where(s => s.Key == PlatformSettingKeys.RegistrationsAfterExpiryKey)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);

        if (value == "allowed")
        {
            return;
        }

        throw new BusinessRuleException(
            "RegistrationPostExpiryBlocked",
            "Registrations are closed because the subscription has expired. Renew the subscription to reopen.");
    }
}
