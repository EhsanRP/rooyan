using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using RooyanEventHandler.Bot.ApiClient;
using RooyanEventHandler.Bot.State;
using RooyanEventHandler.Bot.UpdateHandlers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RooyanEventHandler.Bot.ApiClient;
using RooyanEventHandler.Bot.State;
using RooyanEventHandler.Bot.UpdateHandlers;
using RooyanEventHandler.Infrastructure.Logging;
using Serilog;
using Serilog.Formatting.Json;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

// ---------------------------------------------------------------------------
// Customer bot host (spec §2.1): ONE deployment PER TENANT.
//
// Mode switch (owner decision):
//  - Development: long polling (Bot:Mode = "Polling")
//  - Production : webhook   (Bot:Mode = "Webhook", Bot:BaseUrl used to register)
// The bot holds ONLY transport code — every business rule lives in the backend
// and is enforced server-side through the credential-authenticated REST API.
// ---------------------------------------------------------------------------
Log.Logger = new LoggerConfiguration().WriteTo.Console(new JsonFormatter()).CreateBootstrapLogger();

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    // Config lives NEXT TO THE EXE so the compiled binary runs from anywhere.
    ContentRootPath = AppContext.BaseDirectory
});

// ---- Structured Logging (spec §22) -------------------------------------------
builder.Host.AddBotStructuredLogging("ClientBot", builder.Configuration);

builder.Services.AddSingleton<ConversationStore>();
builder.Services.AddSingleton<IConfigurationHolder, ConfigHolder>();

builder.Services.AddHttpClient<BackendApi>(http =>
{
    http.BaseAddress = new Uri(builder.Configuration["Backend:BaseUrl"] ?? "http://localhost:5000/");
});

builder.Services.AddSingleton<ITelegramBotClient>(sp =>
    new TelegramBotClient(builder.Configuration["Telegram:BotToken"]
                          ?? throw new InvalidOperationException("Telegram:BotToken missing")));

builder.Services.AddSingleton<UpdateDispatcher>();
builder.Services.AddHostedService<PollingService>();
builder.Services.AddHostedService<WebhookConfigurator>();

var app = builder.Build();

// Minimal webhook receiver: POST /webhook → dispatcher (used in Webhook mode).
app.MapPost("/webhook", async (HttpRequest request, UpdateDispatcher dispatcher, ILogger<Program> logger) =>
{
    try
    {
        var update = await request.ReadFromJsonAsync<Update>();
        if (update is not null)
        {
            await dispatcher.HandleAsync(update);
        }
        return Results.Ok();
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Webhook processing failed");
        return Results.StatusCode(500);
    }
});

app.Run();

/// <summary>
/// Development-mode long polling. Inactive when Bot:Mode != "Polling".
/// </summary>
public sealed class PollingService(ITelegramBotClient bot, UpdateDispatcher dispatcher,
    IConfiguration configuration, ILogger<PollingService> logger) : BackgroundService
{
    /// <summary>Runs receive-loop until stopped when polling mode enabled.</summary>
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!string.Equals(configuration["Bot:Mode"], "Polling", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        logger.LogInformation("Starting LONG POLLING update loop");
        bot.StartReceiving(
            new DefaultUpdateHandler((b, update, token) => dispatcher.HandleAsync(update), HandleError),
            cancellationToken: ct);

        await Task.Delay(Timeout.Infinite, ct);
    }

    private Task HandleError(ITelegramBotClient client, Exception exception, CancellationToken token)
    {
        logger.LogError(exception, "Polling error");
        return Task.CompletedTask;
    }
}

/// <summary>
/// Production helper: registers the webhook URL once at startup when
/// Bot:Mode == "Webhook". Validates nothing itself — the API does authz.
/// </summary>
public sealed class WebhookConfigurator(ITelegramBotClient bot, IConfiguration configuration,
    ILogger<WebhookConfigurator> logger) : BackgroundService
{
    /// <summary>Sets or deletes the webhook depending on configuration.</summary>
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var mode = configuration["Bot:Mode"];
        var baseUrl = configuration["Bot:BaseUrl"];

        if (string.Equals(mode, "Webhook", StringComparison.OrdinalIgnoreCase))
        {
            var url = $"{baseUrl}/webhook";
            await bot.SetWebhook(url, dropPendingUpdates: true, cancellationToken: ct);
            logger.LogInformation("Webhook registered at {Url}", url);
        }

        await Task.CompletedTask;
    }
}




