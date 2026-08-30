using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using RooyanEventHandler.Bot.Admin.UpdateHandlers;
using RooyanEventHandler.Infrastructure.Logging;
using Serilog;
using Serilog.Formatting.Json;
using Telegram.Bot;
using Telegram.Bot.Types;

// ---------------------------------------------------------------------------
// CUSTOMER-BOT ADMIN PANEL (spec §11.1, §11.3–§11.5, §12 review flows).
//
// SECURITY MODEL (owner requirement):
// - One deployment PER TENANT, holding that tenant's credential pair.
// - On EVERY first contact from a chat, the acting Telegram id is verified
//   server-side (GET /api/admin/me). NON-ADMINS RECEIVE NOTHING: no menus,
//   no replies beyond a single refusal notice; subsequent messages are ignored.
// - All admin actions additionally re-verify admin rights inside the backend.
// ---------------------------------------------------------------------------
Log.Logger = new LoggerConfiguration().WriteTo.Console(new JsonFormatter()).CreateBootstrapLogger();

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    // Config lives NEXT TO THE EXE so the compiled binary runs from anywhere.
    ContentRootPath = AppContext.BaseDirectory
});

// ---- Structured Logging (spec §22) -------------------------------------------
builder.Host.AddBotStructuredLogging("AdminBot", builder.Configuration);

builder.Services.AddSingleton<AdminConversationStore>();
builder.Services.AddSingleton<IConfigurationHolder, ConfigHolder>();
builder.Services.AddSingleton<AdminGate>();

builder.Services.AddHttpClient<AdminApi>(http =>
{
    http.BaseAddress = new Uri(builder.Configuration["Backend:BaseUrl"] ?? "http://localhost:5000/");
});

builder.Services.AddSingleton<ITelegramBotClient>(sp =>
    new TelegramBotClient(builder.Configuration["Telegram:BotToken"]
                          ?? throw new InvalidOperationException("Telegram:BotToken missing")));

builder.Services.AddSingleton<AdminDispatcher>();
builder.Services.AddHostedService<PollingService>();
builder.Services.AddHostedService<WebhookConfigurator>();

var app = builder.Build();

// Webhook receiver (production mode only).
app.MapPost("/webhook", async (HttpRequest request, AdminDispatcher dispatcher, ILogger<Program> logger) =>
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
/// Development-mode long polling. Inactive unless Bot:Mode == "Polling".
/// </summary>
public sealed class PollingService(ITelegramBotClient bot, AdminDispatcher dispatcher,
    IConfiguration configuration, ILogger<PollingService> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!string.Equals(configuration["Bot:Mode"], "Polling", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        logger.LogInformation("Admin bot LONG POLLING started");
        bot.StartReceiving(
            (_, update, token) => dispatcher.HandleAsync(update),
            (_, ex, _, token) => { logger.LogError(ex, "Polling error"); return Task.CompletedTask; },
            cancellationToken: ct);

        await Task.Delay(Timeout.Infinite, ct);
    }
}

/// <summary>Registers the webhook when Bot:Mode == "Webhook".</summary>
public sealed class WebhookConfigurator(ITelegramBotClient bot, IConfiguration configuration,
    ILogger<WebhookConfigurator> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!string.Equals(configuration["Bot:Mode"], "Webhook", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var url = $"{configuration["Bot:BaseUrl"]}/webhook";
        await bot.SetWebhook(url, dropPendingUpdates: true, cancellationToken: ct);
        logger.LogInformation("Webhook registered at {Url}", url);
    }
}


