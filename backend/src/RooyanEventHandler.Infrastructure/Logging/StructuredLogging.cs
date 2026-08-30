using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Json;

namespace RooyanEventHandler.Infrastructure.Logging;

/// <summary>
/// Shared structured logging configuration for all RooyanEventHandler services.
/// Provides consistent JSON formatting, enrichment, and output across API and bots.
/// </summary>
public static class StructuredLogging
{
    /// <summary>
    /// Configures Serilog with standardized settings for the platform.
    /// </summary>
    /// <param name="builder">Host builder.</param>
    /// <param name="serviceName">Name of the service (e.g., "API", "ClientBot", "AdminBot", "OwnerBot").</param>
    /// <param name="configure">Optional additional configuration.</param>
    public static void AddStructuredLogging(
        this IHostBuilder builder,
        string serviceName,
        Action<LoggerConfiguration, IConfiguration>? configure = null)
    {
        builder.UseSerilog((context, services, loggerConfig) =>
        {
            var config = context.Configuration;
            var env = context.HostingEnvironment.EnvironmentName;

            loggerConfig
                .ReadFrom.Configuration(config)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("ServiceName", serviceName)
                .Enrich.WithProperty("Environment", env)
                .Enrich.WithProperty("MachineName", Environment.MachineName)
                .Enrich.WithProperty("ProcessId", Environment.ProcessId)
                .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .MinimumLevel.Override("System.Net.Http", LogEventLevel.Warning)
                .WriteTo.Console(new JsonFormatter())
                .WriteTo.File(
                    path: $"logs/{serviceName.ToLowerInvariant()}-.log",
                    rollingInterval: RollingInterval.Day,
                    formatter: new JsonFormatter(),
                    retainedFileCountLimit: 30);

            // Apply custom configuration if provided
            configure?.Invoke(loggerConfig, config);
        });
    }

    /// <summary>
    /// Adds structured logging with default settings for bots (no HTTP pipeline).
    /// </summary>
    public static void AddBotStructuredLogging(
        this IHostBuilder builder,
        string botName,
        IConfiguration configuration)
    {
        builder.UseSerilog((context, services, loggerConfig) =>
        {
            var env = context.HostingEnvironment.EnvironmentName;

            loggerConfig
                .ReadFrom.Configuration(configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("ServiceName", botName)
                .Enrich.WithProperty("Environment", env)
                .Enrich.WithProperty("MachineName", Environment.MachineName)
                .Enrich.WithProperty("ProcessId", Environment.ProcessId)
                .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                .MinimumLevel.Override("Telegram.Bot", LogEventLevel.Information)
                .WriteTo.Console(new JsonFormatter())
                .WriteTo.File(
                    path: $"logs/{botName.ToLowerInvariant()}-.log",
                    rollingInterval: RollingInterval.Day,
                    formatter: new JsonFormatter(),
                    retainedFileCountLimit: 30);
        });
    }
}