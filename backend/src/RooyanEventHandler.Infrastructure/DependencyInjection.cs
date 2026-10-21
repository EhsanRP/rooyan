using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.IO;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Infrastructure.Caching;
using RooyanEventHandler.Infrastructure.Limits;
using RooyanEventHandler.Infrastructure.Notifications;
using RooyanEventHandler.Infrastructure.Persistence;
using RooyanEventHandler.Infrastructure.Security;
using RooyanEventHandler.Infrastructure.Telegram;

namespace RooyanEventHandler.Infrastructure;

/// <summary>DI registration for the Infrastructure layer.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registers the PostgreSQL DbContext, security services, cache, plan-limit
    /// checker, template renderer, and the Telegram sender.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configuration">Host configuration (connection string etc.).</param>
    /// <returns>The same collection for chaining.</returns>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(
                configuration.GetConnectionString("Default"),
                npgsql => npgsql.EnableRetryOnFailure(3)));

        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        // Clock used by handlers/audit everywhere; singleton = pure function of UTC now.
        services.AddSingleton<IDateTime, UtcClock>();

        // Cache: IMemoryCache behind IAppCache (spec §19).
        services.AddMemoryCache();
        services.AddSingleton<IAppCache, MemoryAppCache>();

        // Security.
        var keyRingPath = configuration["DataProtection:KeyRingPath"] 
            ?? Path.Combine(AppContext.BaseDirectory, "dataprotection-keys");
        
        services.AddDataProtection()
                .PersistKeysToFileSystem(new DirectoryInfo(keyRingPath))
                .SetApplicationName("RooyanEventHandler");
        services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        services.AddScoped<ICredentialIssuer, CredentialIssuer>();

        // Plan limits + notifications + startup seeding.
        var planEnforcement = new PlanEnforcementOptions
        {
            EnforcementEnabled = configuration
                .GetSection("Plans").GetValue<bool>("EnforcementEnabled", false)
        };
        services.AddSingleton(planEnforcement);
        services.AddScoped<IFeatureLimitService, FeatureLimitService>();
        services.AddScoped<ICapReachedNotifier, Notifications.CapReachedNotifier>();
        services.AddSingleton<INotificationTemplateRenderer>(sp =>
            new JsonNotificationTemplateRenderer(AppContext.BaseDirectory));
        services.AddScoped<TenantTelegramSender>();
        // Handlers depend on the ITelegramFileSender abstraction (SubmitReceipt,
        // UploadPhotoForClientBot) while workers use the concrete type — both must
        // resolve to the same scoped instance. Without this line every receipt
        // submission fails with: Unable to resolve service for type
        // 'ITelegramFileSender' (HTTP 500 on POST api/payments/receipts).
        services.AddScoped<ITelegramFileSender>(sp => sp.GetRequiredService<TenantTelegramSender>());
        services.AddScoped<Persistence.DatabaseSeeder>();

        return services;
    }
}