using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NSubstitute;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Persistence;
using Xunit;

namespace RooyanEventHandler.Application.Tests;

/// <summary>
/// Seeder plan coverage (owner decision 2026-10): standard starter plans
/// TRIAL/BASIC/PRO/UNLIM with concrete prices, legacy plans deactivated when
/// unused, subscribed plans never touched, UNLIM never repaired.
/// </summary>
public sealed class DatabaseSeederTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly DatabaseSeeder _seeder;

    public DatabaseSeederTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);

        var hasher = Substitute.For<IPasswordHasher>();
        hasher.Hash(Arg.Any<string>()).Returns(callInfo => "hash:" + callInfo.Arg<string>());

        var logger = Substitute.For<ILogger<DatabaseSeeder>>();
        _seeder = new DatabaseSeeder(_db, hasher, logger);
    }

    private IConfiguration EmptyConfig() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();

    private static PlanFeature Feature(Guid planId, string key, bool enabled = false, long? limit = null) => new()
    {
        PlanId = planId,
        FeatureKey = key,
        IsEnabled = enabled,
        LimitValue = limit
    };

    [Fact]
    public async Task Seeds_StandardPlans_WithPrices_AndDormantCatalog()
    {
        await _seeder.SeedAsync(EmptyConfig());

        var trial = await _db.Plans.SingleAsync(p => p.Code == "TRIAL");
        var basic = await _db.Plans.SingleAsync(p => p.Code == "BASIC");
        var pro = await _db.Plans.SingleAsync(p => p.Code == "PRO");
        var unlim = await _db.Plans.SingleAsync(p => p.Code == "UNLIM");

        Assert.Equal((PlanType.Trial, 14, 0L), (trial.Type, trial.BillingPeriodDays, trial.PriceRial));
        Assert.Equal((PlanType.Paid, 30, 3_500_000L), (basic.Type, basic.BillingPeriodDays, basic.PriceRial));
        Assert.Equal((PlanType.Paid, 30, 7_700_000L), (pro.Type, pro.BillingPeriodDays, pro.PriceRial));
        Assert.Equal((PlanType.Paid, 3650, 0L), (unlim.Type, unlim.BillingPeriodDays, unlim.PriceRial));

        foreach (var plan in new[] { trial, basic, pro, unlim })
        {
            Assert.True(plan.IsActive);
            Assert.Equal(FeatureKeys.Catalog.Length, plan.Features.Count);
            Assert.All(plan.Features, f => Assert.False(f.IsEnabled));
        }
    }

    [Fact]
    public async Task LegacyPlans_WhenUnused_Deleted()
    {
        _db.Plans.Add(new Plan
        {
            Code = "FREE",
            Name = "Free",
            Type = PlanType.Free,
            BillingPeriodDays = 36500,
            IsActive = true
        });
        await _db.SaveChangesAsync();

        await _seeder.SeedAsync(EmptyConfig());

        // Owner request: unused legacy plans are REMOVED from the database, so the
        // owner-bot plans list shows only the three main plans + UNLIM.
        Assert.False(await _db.Plans.AnyAsync(p => p.Code == "FREE" && p.DeletedAt == null));
    }

    [Fact]
    public async Task UsedPlan_NeverTouched_NamePriceAndFeaturesKept()
    {
        var bot = new BotInstance
        {
            Name = "SeedBot",
            BotUsername = "seed_bot",
            TelegramBotId = "seed_bot",
            BotTokenEncrypted = "enc",
            Status = BotInstanceStatus.Active
        };
        var business = new Plan
        {
            Code = "BUSINESS",
            Name = "Old Business",
            Type = PlanType.Paid,
            BillingPeriodDays = 45,
            PriceRial = 123,
            IsActive = true
        };
        business.Features.Add(Feature(business.Id, FeatureKeys.MaxActiveEvents, enabled: true, limit: 9));
        _db.BotInstances.Add(bot);
        _db.Plans.Add(business);
        _db.SaveChanges();
        _db.Subscriptions.Add(new Subscription
        {
            BotInstanceId = bot.Id,
            PlanId = business.Id,
            Plan = business,
            Status = SubscriptionStatus.Active,
            StartsAt = DateTimeOffset.UtcNow.AddDays(-1),
            EndsAt = DateTimeOffset.UtcNow.AddDays(29),
            GraceEndsAt = DateTimeOffset.UtcNow.AddDays(32)
        });
        await _db.SaveChangesAsync();

        await _seeder.SeedAsync(EmptyConfig());

        var after = await _db.Plans.SingleAsync(p => p.Code == "BUSINESS");
        Assert.True(after.IsActive);
        Assert.Equal("Old Business", after.Name);
        Assert.Equal(45, after.BillingPeriodDays);
        Assert.Equal(123, after.PriceRial);
        Assert.Contains(after.Features, f => f.FeatureKey == FeatureKeys.MaxActiveEvents && f.IsEnabled && f.LimitValue == 9);
    }

    [Fact]
    public async Task Repair_DisablesPreEnabledFeatureRows_OfUnusedStarter()
    {
        // Pre-BASIC leak: a starter plan with an enabled feature gets normalized.
        var trial = new Plan
        {
            Code = "TRIAL",
            Name = "Trial",
            Type = PlanType.Trial,
            BillingPeriodDays = 14,
            IsActive = true
        };
        trial.Features.Add(Feature(trial.Id, FeatureKeys.MaxActiveEvents, enabled: true, limit: 5));
        _db.Plans.Add(trial);
        await _db.SaveChangesAsync();

        await _seeder.SeedAsync(EmptyConfig());

        var after = await _db.Plans.Include(p => p.Features).SingleAsync(p => p.Code == "TRIAL");
        Assert.All(after.Features, f => Assert.False(f.IsEnabled));
        Assert.All(after.Features, f => Assert.Null(f.LimitValue));
    }

    [Fact]
    public async Task UnlimPlan_NeverRepaired()
    {
        // UNLIM is the owner's own unlimited plan: whatever the owner enables via
        // the API stays — the seeder never normalizes it.
        var unlim = new Plan
        {
            Code = "UNLIM",
            Name = "نامحدود (سفارشی)",
            Type = PlanType.Paid,
            BillingPeriodDays = 3650,
            IsActive = true
        };
        unlim.Features.Add(Feature(unlim.Id, FeatureKeys.MaxEventsPerPeriod, enabled: true, limit: 999));
        _db.Plans.Add(unlim);
        await _db.SaveChangesAsync();

        await _seeder.SeedAsync(EmptyConfig());

        var after = await _db.Plans.Include(p => p.Features).SingleAsync(p => p.Code == "UNLIM");
        Assert.Equal("نامحدود (سفارشی)", after.Name);
        Assert.Contains(after.Features, f => f.FeatureKey == FeatureKeys.MaxEventsPerPeriod && f.IsEnabled);
    }

    [Fact]
    public async Task Seed_IsIdempotent()
    {
        await _seeder.SeedAsync(EmptyConfig());
        await _seeder.SeedAsync(EmptyConfig());

        foreach (var code in DatabaseSeeder.StarterCodes)
        {
            Assert.Equal(1, await _db.Plans.CountAsync(p => p.Code == code));
        }
    }

    public void Dispose() => _db.Dispose();
}
