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
/// - Creates five DORMANT starter plans: TRIAL, FREE, PRO, BUSINESS, ENTERPRISE.
///
/// Owner decision on plans: every plan carries the IDENTICAL limitation catalog
/// with IsEnabled=false and LimitValue=null at seed time. The platform owner
/// activates each limitation (with its amount) later via
/// PATCH /api/platform/plans/{id}/features/{key}. Nothing is pre-enabled.
///
/// Repair rule: a starter plan is normalized back to the disabled catalog ONLY
/// while no Subscription references it — once subscribed, it is never touched.
///
/// Why not an EF migration: passwords need the Identity PBKDF2 hasher at runtime.
/// </remarks>
public sealed class DatabaseSeeder(
    IAppDbContext db,
    IPasswordHasher hasher,
    ILogger<DatabaseSeeder> logger)
{
    /// <summary>The starter plan codes, in display order.</summary>
    public static readonly string[] StarterCodes = ["TRIAL", "FREE", "PRO", "BUSINESS", "ENTERPRISE"];

    /// <summary>Executes the seed. Safe to run repeatedly.</summary>
    /// <param name="configuration">Host configuration for Seed:* values.</param>
    public async Task SeedAsync(IConfiguration configuration)
    {
        await EnsureAdminAsync(configuration);
        await EnsurePlansAsync();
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
    /// Ensures all five dormant starter plans exist and normalizes any that were
    /// seeded by an older version (pre-enabled features) back to the dormant state.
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

        var starters = await db.Plans
            .Include(p => p.Features)
            .Where(p => StarterCodes.Contains(p.Code))
            .ToListAsync();

        foreach (var plan in starters)
        {
            // Never touch a plan that is in actual use.
            if (await db.Subscriptions.AnyAsync(s => s.PlanId == plan.Id))
            {
                continue;
            }

            var needsRepair = plan.Features.Count != FeatureKeys.Catalog.Length ||
                              plan.Features.Any(f => f.IsEnabled);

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

        await db.SaveChangesAsync();
    }

    /// <summary>Builds one dormant plan: full identical catalog, everything off.</summary>
    /// <param name="code">Stable unique plan code.</param>
    private static Plan BuildDormantPlan(string code)
    {
        var (name, type, days) = code switch
        {
            "TRIAL" => ("Trial", PlanType.Trial, 14),
            "FREE" => ("Free", PlanType.Free, 36500),
            "PRO" => ("Pro", PlanType.Paid, 30),
            "BUSINESS" => ("Business", PlanType.Paid, 30),
            _ => ("Enterprise", PlanType.Paid, 30)
        };

        var plan = new Plan
        {
            Code = code,
            Name = name,
            Type = type,
            PriceRial = 0,           // owner sets pricing when activating the plan
            BillingPeriodDays = days,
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

