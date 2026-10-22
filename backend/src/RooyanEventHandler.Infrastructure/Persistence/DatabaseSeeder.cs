using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Infrastructure.Persistence;

/// <summary>
/// Idempotent startup seeder (runs in Development, or whenever <c>Seed:Enabled=true</c>).
/// </summary>
/// <remarks>
/// - Creates the first platform super-admin (<c>Seed:AdminUsername</c>/<c>Seed:AdminPassword</c>).
/// - Creates the STANDARD starter plans: TRIAL, BASIC, PRO, UNLIM (owner
///   decision 2026-10). Legacy FREE/BUSINESS/ENTERPRISE plans are deactivated
///   when unused; their rows and history are kept.
///
/// Owner decision on plans: every plan carries the IDENTICAL limitation catalog
/// with IsEnabled=false and LimitValue=null at seed time. The platform owner
/// activates each limitation (with its amount) later via
/// PATCH /api/platform/plans/{id}/features/{key}. Nothing is pre-enabled.
///
/// Repair rule: a starter plan is normalized back to the disabled catalog ONLY
/// while no Subscription references it — once subscribed, it is never touched.
/// UNLIM is created once but NEVER repaired (it is the owner's own unlimited
/// plan: zero active caps stay zero).
///
/// Why not an EF migration: passwords need the Identity PBKDF2 hasher at runtime.
/// </remarks>
public sealed class DatabaseSeeder(
    IAppDbContext db,
    IPasswordHasher hasher,
    ILogger<DatabaseSeeder> logger)
{
    /// <summary>Starter plan codes; UNLIM is the owner's own unlimited plan.</summary>
    public static readonly string[] StarterCodes = ["TRIAL", "BASIC", "PRO", "UNLIM"];

    /// <summary>Legacy starter codes from the pre-BASIC seeder — kept, deactivated when unused.</summary>
    public static readonly string[] LegacyCodes = ["FREE", "BUSINESS", "ENTERPRISE"];

    /// <summary>(Name, Type, BillingPeriodDays, PriceRial) for each starter code.</summary>
    private static readonly Dictionary<string, (string Name, PlanType Type, int Days, long Price)> StarterSpecs =
        new()
        {
            ["TRIAL"] = ("Trial", PlanType.Trial, 14, 0),                 // رایگان
            ["BASIC"] = ("Basic", PlanType.Paid, 30, 3_500_000),           // ۳,۵۰۰,۰۰۰ ریال
            ["PRO"] = ("Pro", PlanType.Paid, 30, 7_700_000),           // ۷,۷۰۰,۰۰۰ ریال
            ["UNLIM"] = ("Unlimited", PlanType.Paid, 3650, 0)          // نامحدود
        };

    /// <summary>Executes the seed. Safe to run repeatedly.</summary>
    /// <param name="configuration">Host configuration for Seed:* values.</param>
    public async Task SeedAsync(IConfiguration configuration)
    {
        await EnsureAdminAsync(configuration);
        await EnsurePlatformOwnersAsync(); // first: clean tracker before plan-repair churn
        await EnsurePlatformSettingsAsync(); // G2: default toggles, create-if-missing
        await EnsurePlansAsync();
    }

    /// <summary>Initial platform owners of the Service Ownership Bot (Telegram id → profile).</summary>
    /// <remarks>Create-if-missing like UNLIM: rows are NEVER repaired afterwards.</remarks>
    private static readonly (long TelegramUserId, string Username, string DisplayName)[] SeedOwners =
    [
        (8870350101, "Rouyan_support", "پشتیبانی رویان"),
        (597797446, "Lockhid", "Lockhid")
    ];

    /// <summary>Creates the seeded platform owners if their Telegram id is absent.
    /// Never rethrows: a broken store must not block a deployment boot.</summary>
    private async Task EnsurePlatformOwnersAsync()
    {
        try
        {
            var existing = await db.PlatformOwners
                .Where(o => SeedOwners.Select(s => s.TelegramUserId).Contains(o.TelegramUserId))
                .Select(o => o.TelegramUserId)
                .ToListAsync();

            var missing = SeedOwners.Where(s => !existing.Contains(s.TelegramUserId));
            var added = 0;

            foreach (var (telegramUserId, username, displayName) in missing)
            {
                db.PlatformOwners.Add(new PlatformOwner
                {
                    TelegramUserId = telegramUserId,
                    Username = username,
                    DisplayName = displayName,
                    IsActive = true
                });
                added++;
            }

            if (added > 0)
            {
                await db.SaveChangesAsync();
                logger.LogInformation("Seeded {Count} platform owners", added);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Platform owner seeding failed — skipped");
        }
    }

    /// <summary>
    /// G2: creates platform-wide settings that are still missing with their
    /// DEFAULT values (decision 3: registrations after a full expiry start
    /// BLOCKED). Create-if-missing like the admin/owners — an existing row is
    /// NEVER touched so the owner's toggles survive reboots.
    /// </summary>
    private async Task EnsurePlatformSettingsAsync()
    {
        try
        {
            var existingKeys = await db.PlatformSettings.Select(s => s.Key).ToListAsync();

            if (!existingKeys.Contains(RooyanEventHandler.Application.Features.Platform.PlatformSettingKeys.RegistrationsAfterExpiryKey))
            {
                db.PlatformSettings.Add(new PlatformSetting
                {
                    Key = RooyanEventHandler.Application.Features.Platform.PlatformSettingKeys.RegistrationsAfterExpiryKey,
                    Value = RooyanEventHandler.Application.Features.Platform.PlatformSettingKeys.RegistrationsAfterExpiryDefault
                });
                await db.SaveChangesAsync();
                logger.LogInformation("Seeded default platform setting Registrations.AfterExpiry=blocked");
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Platform setting seeding failed — skipped");
        }
    }

    /// <summary>Creates the initial platform admin if missing.</summary>
    private async Task EnsureAdminAsync(IConfiguration configuration)
    {
        var username = configuration["Seed:AdminUsername"] ?? "admin";
        var password = configuration["Seed:AdminPassword"];

        if (await db.PlatformAdminUsers.AnyAsync(u => u.Username == username))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("Seed: no password configured for admin '{Username}' — skipped", username);
            return;
        }

        db.PlatformAdminUsers.Add(new PlatformAdminUser
        {
            Username = username,
            PasswordHash = hasher.Hash(password),
            IsActive = true
        });

        await db.SaveChangesAsync();
        logger.LogInformation("Seeded platform admin '{Username}'", username);
    }

    /// <summary>
    /// Ensures the standard starter plans exist, aligns UNUSED starters to the
    /// spec (name/type/days/price + dormant catalog), DELETES unused legacy plans,
    /// and never touches subscribed or UNLIM rows.
    /// </summary>
    private async Task EnsurePlansAsync()
    {
        foreach (var code in StarterCodes)
        {
            if (!await db.Plans.AnyAsync(p => p.Code == code))
            {
                db.Plans.Add(BuildDormantPlan(code));
            }
        }

        await db.SaveChangesAsync();

        // Legacy plans (FREE/BUSINESS/ENTERPRISE): unreferenced rows are DELETED
        // for good (owner request: the database keeps only TRIAL/BASIC/PRO + UNLIM);
        // a legacy row that still has subscriptions cannot be deleted safely, so it
        // is kept deactivated instead.
        var legacy = await db.Plans
            .Where(p => LegacyCodes.Contains(p.Code) && p.DeletedAt == null)
            .ToListAsync();

        foreach (var plan in legacy)
        {
            if (await db.Subscriptions.AnyAsync(s => s.PlanId == plan.Id))
            {
                continue; // referenced plans are never touched (kept exactly as the subscriptions need them)
            }

            db.PlanFeatures.RemoveRange(
                await db.PlanFeatures.Where(f => f.PlanId == plan.Id).ToListAsync());
            db.Plans.Remove(plan);
            logger.LogInformation("Legacy plan '{Code}' unused — deleted", plan.Code);
        }

        await db.SaveChangesAsync();

        var starters = await db.Plans
            .Include(p => p.Features)
            .Where(p => StarterCodes.Contains(p.Code))
            .Where(p => p.Code != "UNLIM") // UNLIM is never normalized/limited
            .ToListAsync();

        foreach (var plan in starters)
        {
            // Never touch a plan that is in actual use.
            if (await db.Subscriptions.AnyAsync(s => s.PlanId == plan.Id))
            {
                continue;
            }

            var needsRepair = plan.Features.Count != FeatureKeys.Catalog.Length ||
                              plan.Features.Any(f => f.IsEnabled) ||
                              StarterSpecs.TryGetValue(plan.Code, out var spec) &&
                              (plan.Name != spec.Name || plan.Type != spec.Type ||
                               plan.BillingPeriodDays != spec.Days || plan.PriceRial != spec.Price);

            if (!needsRepair)
            {
                continue;
            }

            // Repair must NEVER crash the host: a failing plan is logged and
            // skipped so the API can still boot and serve traffic. The next
            // boot retries the repair.
            try
            {
                await RepairPlanAsync(plan);
            }
            catch (DbUpdateConcurrencyException concurrency)
            {
                logger.LogWarning(concurrency,
                    "Plan repair raced for '{Code}' — reloading and retrying once", plan.Code);
                if (db is DbContext concrete)
                {
                    foreach (var entry in concrete.ChangeTracker.Entries().ToList())
                    {
                        entry.State = EntityState.Detached;
                    }
                }

                var fresh = await db.Plans
                    .Include(p => p.Features)
                    .FirstOrDefaultAsync(p => p.Id == plan.Id);
                if (fresh is null)
                {
                    continue;
                }

                try
                {
                    await RepairPlanAsync(fresh);
                }
                catch (Exception retryEx)
                {
                    logger.LogError(retryEx, "Plan repair retry failed for '{Code}' — skipped", plan.Code);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Plan repair failed for '{Code}' — skipped", plan.Code);
            }
        }
        logger.LogInformation("Starter plans verified: {Codes} (all limitations inactive)", string.Join(", ", StarterCodes));
    }

    /// <summary>
    /// Normalizes one starter plan back to the dormant catalog (full key set,
    /// everything off). Soft-deletes stale rows first so the filtered unique
    /// index (PlanId, FeatureKey) never collides with the re-inserts.
    /// </summary>
    private async Task RepairPlanAsync(Plan plan)
    {
        var stale = plan.Features.ToList();
        db.PlanFeatures.RemoveRange(stale);
        plan.Features.Clear();

        // Soft-delete pass FIRST: inserts must land in a separate batch from
        // the tombstones.
        await db.SaveChangesAsync();

        foreach (var key in FeatureKeys.Catalog)
        {
            plan.Features.Add(new PlanFeature
            {
                PlanId = plan.Id,
                FeatureKey = key,
                IsEnabled = false,
                LimitValue = null
            });
        }

        // Align metadata to the standard spec (name/type/days/price).
        if (StarterSpecs.TryGetValue(plan.Code, out var spec))
        {
            plan.Name = spec.Name;
            plan.Type = spec.Type;
            plan.BillingPeriodDays = spec.Days;
            plan.PriceRial = spec.Price;
        }

        await db.SaveChangesAsync();
    }

    /// <summary>Builds one dormant plan: full identical catalog, everything off, standard spec.</summary>
    /// <param name="code">Stable unique plan code.</param>
    private static Plan BuildDormantPlan(string code)
    {
        var spec = StarterSpecs[code];

        var plan = new Plan
        {
            Code = code,
            Name = spec.Name,
            Type = spec.Type,
            PriceRial = spec.Price,
            BillingPeriodDays = spec.Days,
            IsActive = true
        };

        foreach (var key in FeatureKeys.Catalog)
        {
            plan.Features.Add(new PlanFeature
            {
                PlanId = plan.Id,
                FeatureKey = key,
                IsEnabled = false,   // owner decision: dormant until activated
                LimitValue = null
            });
        }

        return plan;
    }
}

