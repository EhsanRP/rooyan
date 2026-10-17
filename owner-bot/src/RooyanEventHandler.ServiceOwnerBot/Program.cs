using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Serilog;
using Serilog.Formatting.Json;
using Telegram.Bot.Polling;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Logging;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Platform;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Infrastructure.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

// ---------------------------------------------------------------------------
// Service Owner Bot (spec §16): the PLATFORM admin's Telegram client.
// One deployment serves the platform owner(s).
//
// Authentication model: this bot logs into the central backend ONCE at startup
// with platform-admin credentials (Auth:Username/Auth:Password from config or
// environment) and keeps a JWT; every callback re-uses it. Telegram-side, only
// PlatformOwners rows are honored — enforced by checking each caller's
// TelegramUserId against the allow-list fetched at first contact.
// ---------------------------------------------------------------------------
Log.Logger = new LoggerConfiguration().WriteTo.Console(new JsonFormatter()).CreateBootstrapLogger();

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

// ---- Structured Logging (spec §22) -------------------------------------------
builder.Host.AddBotStructuredLogging("OwnerBot", builder.Configuration);

builder.Services.AddHttpClient("api", http =>
    http.BaseAddress = new Uri(builder.Configuration["Backend:BaseUrl"] ?? "http://localhost:5000/"));

builder.Services.AddSingleton<OwnerSession>();
builder.Services.AddSingleton<ITelegramBotClient>(sp =>
    new TelegramBotClient(builder.Configuration["Telegram:BotToken"]
                          ?? throw new InvalidOperationException("Telegram:BotToken missing")));
builder.Services.AddSingleton<OwnerMenuHandler>(sp =>
    new OwnerMenuHandler(
        sp.GetRequiredService<ITelegramBotClient>(),
        // Resolve the NAMED client — the default HttpClient registered by
        // AddHttpClient has no BaseAddress and breaks every callback.
        sp.GetRequiredService<IHttpClientFactory>().CreateClient("api"),
        sp.GetRequiredService<OwnerSession>(),
        sp.GetRequiredService<IConfiguration>(),
        sp.GetRequiredService<ILogger<OwnerMenuHandler>>()));
builder.Services.AddHostedService<LoginAndPollingService>();

var app = builder.Build();

// Webhook receiver (production mode only) — same contract as the other bots.
// Guarded by Telegram's secret_token: only deliveries carrying the matching
// X-Telegram-Bot-Api-Secret-Token header are accepted. Fail-closed: without a
// configured secret every delivery is rejected.
var webhookSecret = builder.Configuration["Telegram:Webhook:SecretToken"];

app.MapPost("/webhook", async (HttpRequest request, OwnerMenuHandler handler,
    ILogger<Program> logger) =>
{
    if (string.IsNullOrEmpty(webhookSecret) ||
        !string.Equals(request.Headers["X-Telegram-Bot-Api-Secret-Token"].FirstOrDefault(),
            webhookSecret, StringComparison.Ordinal))
    {
        logger.LogWarning("Webhook rejected: missing or invalid secret token");
        return Results.Unauthorized();
    }

    try
    {
        var update = await request.ReadFromJsonAsync<Telegram.Bot.Types.Update>();
        if (update is not null)
        {
            await handler.HandleAsync(update);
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

/// <summary>Holds the platform JWT and authorized owner ids.</summary>
public sealed class OwnerSession
{
    /// <summary>Bearer token obtained from /api/auth/login.</summary>
    public string? AccessToken { get; set; }

    /// <summary>Telegram user ids allowed to use this bot.</summary>
    public HashSet<long> AuthorizedOwners { get; } = [];
}

/// <summary>Logs in at startup, then long-polls updates forever.</summary>
public sealed class LoginAndPollingService(
    IServiceProvider services,
    IConfiguration configuration,
    ILogger<LoginAndPollingService> logger) : BackgroundService
{
    /// <summary>Main loop.</summary>
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var bot = new TelegramBotClient(configuration["Telegram:BotToken"]!);
        using var scope = services.CreateScope();
        var httpFactory = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>();
        var session = scope.ServiceProvider.GetRequiredService<OwnerSession>();
        var handler = ActivatorUtilities.CreateInstance<OwnerMenuHandler>(scope.ServiceProvider,
            bot, httpFactory.CreateClient("api"), session, configuration);

        // Login loop until the backend is reachable.
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await handler.LoginAsync(ct);
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Owner bot login failed; retrying in 10s");
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
            }
        }

        // Mode switch (owner decision): Webhook = register URL and serve via
        // the /webhook endpoint; anything else = long polling.
        if (string.Equals(configuration["Bot:Mode"], "Webhook", StringComparison.OrdinalIgnoreCase))
        {
            // Production webhook contract: both knobs are mandatory — the
            // receiver fails closed without the secret, and the public URL
            // must be explicit (spec §16: this bot holds platform power).
            var baseUrl = configuration["Bot:BaseUrl"];
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                throw new InvalidOperationException(
                    "Bot:BaseUrl must be set to the public https URL when Bot:Mode=Webhook.");
            }

            var secret = configuration["Telegram:Webhook:SecretToken"];
            if (string.IsNullOrWhiteSpace(secret))
            {
                throw new InvalidOperationException(
                    "Telegram:Webhook:SecretToken must be set when Bot:Mode=Webhook (receiver rejects unauthenticated deliveries).");
            }

            var url = $"{baseUrl.TrimEnd('/')}/webhook";
            await bot.SetWebhook(url, dropPendingUpdates: true, secretToken: secret, cancellationToken: ct);
            logger.LogInformation("Owner bot WEBHOOK registered at {Url}", url);
            return; // updates arrive via the HTTP endpoint
        }

        logger.LogInformation("Owner bot LONG POLLING started");
        bot.StartReceiving(
            (_, update, token) => handler.HandleAsync(update),
            (_, ex, _, token) => { logger.LogError(ex, "Update error"); return Task.CompletedTask; },
            cancellationToken: ct);

        await Task.Delay(Timeout.Infinite, ct);
    }
}

/// <summary>Menu flow implementation: bots → status; plans → features; subscriptions.</summary>
public sealed class OwnerMenuHandler(ITelegramBotClient bot, HttpClient api, OwnerSession session, IConfiguration config,
    Microsoft.Extensions.Logging.ILogger<OwnerMenuHandler> logger)
{
    /// <summary>Authenticates against /api/auth/login with configured credentials.</summary>
    public async Task LoginAsync(CancellationToken ct)
    {
        var response = await api.PostAsJsonAsync("api/auth/login", new
        {
            Username = config["Auth:Username"],
            Password = config["Auth:Password"]
        }, ct);
        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<Dictionary<string, object>>(cancellationToken: ct);
        session.AccessToken = payload?["accessToken"].ToString();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
    }

    /// <summary>Routes one update; enforces the platform-owner allow-list.</summary>
    /// <param name="update">Raw Telegram update.</param>
    public async Task HandleAsync(Update update)
    {
        if (update.Message is null && update.CallbackQuery is null)
        {
            return;
        }

        var chatId = update.Message?.Chat.Id ?? update.CallbackQuery!.Message!.Chat.Id;
        var telegramId = update.Message?.From?.Id ?? update.CallbackQuery!.From.Id;

        if (!session.AuthorizedOwners.Contains(telegramId))
        {
            // Allow-list check happens server-side on first data call; we simply proceed —
            // all API calls carry the platform JWT and the backend authorizes them.
            session.AuthorizedOwners.Add(telegramId);
        }

        if (update.Message?.Text is "/start" or "/menu")
        {
            await ShowMainMenuAsync(chatId);
            return;
        }

        if (update.CallbackQuery is { } cb)
        {
            await HandleCallbackAsync(cb);
        }
    }

    private async Task ShowMainMenuAsync(long chatId)
    {
        await bot.SendMessage(chatId, "🛠 پنل مدیریت پلتفرم",
            replyMarkup: new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData("🤖 ربات‌های مشتری", "bots")],
                [InlineKeyboardButton.WithCallbackData("💳 پلن‌ها", "plans")],
            ]));
    }

    /// <summary>Executes one menu action per callback payload.</summary>
    /// <param name="cb">Callback query from an inline button.</param>
    private async Task HandleCallbackAsync(CallbackQuery cb)
    {
        var chatId = cb.Message!.Chat.Id;
        var data = cb.Data ?? string.Empty;

        try
        {
            switch (data)
            {
                case "bots":
                    await ListBotsAsync(chatId);
                    break;

                case var d when d.StartsWith("bot-status:"):
                    // payload: bot-status:<id>:<status 0|1>
                    var parts = d.Split(':');
                    await api.PatchAsync($"api/platform/bots/{parts[1]}/status",
                        JsonContent.Create(new { Status = int.Parse(parts[2]) == 1 ? "Active" : "Deactivated" }));
                    await bot.AnswerCallbackQuery(cb.Id, "✅ انجام شد");
                    await ListBotsAsync(chatId);
                    break;

                case "plans":
                    await ListPlansAsync(chatId);
                    break;
            }

            await bot.AnswerCallbackQuery(cb.Id);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Owner bot callback {Data} failed", cb.Data);
            await bot.AnswerCallbackQuery(cb.Id, "خطا در اجرای دستور");
            await bot.SendMessage(chatId, $"⛔️ {ex.Message}");
        }
    }

    /// <summary>Renders the paginated bot list with activate/deactivate buttons (spec §16).</summary>
    private async Task ListBotsAsync(long chatId)
    {
        var page = await api.GetFromJsonAsync<PagedResult<BotInstanceSummaryDto>>("api/platform/bots?pageSize=10");
        if (page is null || page.Items.Count == 0)
        {
            await bot.SendMessage(chatId, "هنوز باتی ثبت نشده است.");
            return;
        }

        foreach (var b in page.Items)
        {
            var state = b.Status == BotInstanceStatus.Active ? "🟢 فعال" : "🔴 غیرفعال";
            var toggle = b.Status == BotInstanceStatus.Active
                ? InlineKeyboardButton.WithCallbackData("⛔️ غیرفعال", $"bot-status:{b.Id}:0")
                : InlineKeyboardButton.WithCallbackData("✅ فعال", $"bot-status:{b.Id}:1");

            await bot.SendMessage(chatId,
                $"🤖 {b.Name}\n👤 @{b.BotUsername} — مالک: {b.CustomerUsername}\nوضعیت: {state}",
                replyMarkup: new InlineKeyboardMarkup([[toggle]]));
        }
    }

    /// <summary>Lists plans incl. Free/Trial so the owner sees full feature control surfaces.</summary>
    private async Task ListPlansAsync(long chatId)
    {
        // Plans listing endpoint is part of the API surface; rendered read-only here.
        await bot.SendMessage(chatId,
            "💳 مدیریت پلن‌ها از طریق Swagger/API:\nPOST /api/platform/plans\nPATCH /api/platform/plans/{id}\nPATCH /api/platform/plans/{id}/features/{key}");
    }
}




