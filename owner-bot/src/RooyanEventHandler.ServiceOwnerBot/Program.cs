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

/// <summary>Holds the platform JWT, the owner allow-list cache, and open inputs.</summary>
public sealed class OwnerSession
{
    /// <summary>Bearer token obtained from /api/auth/login.</summary>
    public string? AccessToken { get; set; }

    /// <summary>Cached ACTIVE platform owners (allow-list for every update).</summary>
    public List<PlatformOwnerDto>? Owners { get; set; }

    /// <summary>When the owner list was refreshed (TTL-gated re-fetch).</summary>
    public DateTimeOffset OwnersFetchedAt { get; set; }

    /// <summary>Active free-text input (numeric quota amount) the owner must send.</summary>
    public PendingAdjustment? Pending { get; set; }

    /// <summary>Active settings → owner-admins invite wizard (id → username).</summary>
    public PendingOwnerInvite? PendingOwnerInvite { get; set; }
}

/// <summary>State of the "add platform owner" wizard inside the settings menu.</summary>
public sealed class PendingOwnerInvite
{
    /// <summary>Chat that is answering the wizard.</summary>
    public required long ChatId { get; init; }

    /// <summary>Message id of the wizard prompt (for edit-in-place results).</summary>
    public required long PromptMessageId { get; init; }

    /// <summary>Parsed Telegram id once step 1 is accepted (null while awaiting it).</summary>
    public long? TelegramUserId { get; set; }
}

/// <summary>State of one awaited numeric quota input.</summary>
public sealed class PendingAdjustment
{
    /// <summary>Admin (group) bot id the adjustment targets.</summary>
    public required Guid AdminBotId { get; init; }

    /// <summary>Increase ("up") or decrease ("down").</summary>
    public required string Direction { get; init; }

    /// <summary>days | events | participants.</summary>
    public required string Kind { get; init; }

    /// <summary>Chat the prompt message lives in.</summary>
    public required long ChatId { get; init; }

    /// <summary>Message id of the prompt to edit with the result.</summary>
    public required long PromptMessageId { get; init; }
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
        // Use the DI-registered singleton handler (and its single "api" client
        // instance) so the JWT set by LoginAsync is shared with the webhook path.
        var handler = scope.ServiceProvider.GetRequiredService<OwnerMenuHandler>();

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

        // Owner access control (spec §16): only ACTIVE PlatformOwner rows may use
        // this bot. Platform-scoped mutations are too powerful for open access.
        if (!await IsAuthorizedOwnerAsync(telegramId))
        {
            if (update.CallbackQuery is { } denied)
            {
                await bot.AnswerCallbackQuery(denied.Id, "⛔️ دسترسی ندارید", showAlert: true);
            }
            else
            {
                await bot.SendMessage(chatId, "⛔️ این ربات مخصوص مدیران پلتفرم است.");
            }
            return;
        }

        // Pending OWNER-INVITE input (settings → owner admins → add) comes first.
        if (update.Message?.Text is { } ownerInviteText && session.PendingOwnerInvite is { } invite &&
            invite.ChatId == chatId)
        {
            await HandlePendingOwnerInviteAsync(chatId, ownerInviteText.Trim());
            return;
        }

        // Numeric quota input wins over the menu flow while it is pending.
        if (update.Message?.Text is { } pendingText && session.Pending is { } pending &&
            pending.ChatId == chatId && pendingText is not "/cancel")
        {
            await ApplyPendingNumberAsync(chatId, pending, pendingText.Trim());
            return;
        }

        // Bottom reply-menu buttons (ترکیبی) land here as plain texts.
        if (update.Message?.Text is "🤖 مشتریان")
        {
            await ShowGroupsSummaryAsync(chatId, messageId: null);
            return;
        }

        if (update.Message?.Text is "💳 پلن‌ها")
        {
            await ShowPlansAsync(chatId, messageId: null);
            return;
        }

        if (update.Message?.Text is "⚙️ تنظیمات")
        {
            await ShowSettingsMenuAsync(chatId, messageId: null);
            return;
        }

        if (update.Message?.Text is "/start" or "/menu" or "/cancel")
        {
            session.Pending = null; // any menu command cancels an open input
            session.PendingOwnerInvite = null;
            await ShowMainMenuAsync(chatId);
            return;
        }

        if (update.CallbackQuery is { } cb)
        {
            await HandleCallbackAsync(cb);
        }
    }

    private static ReplyKeyboardMarkup BottomMenu => new([["🤖 مشتریان", "💳 پلن‌ها"], ["⚙️ تنظیمات"]])
    {
        ResizeKeyboard = true,
        IsPersistent = true
    };

    /// <summary>Main menu: persistent BOTTOM reply keyboard (mixed UI) + hint.</summary>
    private async Task ShowMainMenuAsync(long chatId)
    {
        await bot.SendMessage(chatId,
            "🛠 پنل مدیریت پلتفرم\nاز دکمه‌های پایین چت استفاده کن؛ جزئیات با کلیک در پیام‌ها باز می‌شوند.",
            replyMarkup: BottomMenu);
    }

    // ─── Owner access (PlatformOwner allow-list) ────────────────────────────

    /// <summary>True when the Telegram id matches an ACTIVE platform owner.</summary>
    private async Task<bool> IsAuthorizedOwnerAsync(long telegramId)
    {
        var owners = await GetOwnersAsync();
        return owners.Any(o => o.TelegramUserId == telegramId && o.IsActive);
    }

    /// <summary>Fetches the platform-owner allow-list (cached 5 minutes).</summary>
    private async Task<List<PlatformOwnerDto>> GetOwnersAsync()
    {
        if (session.Owners is { } cached &&
            DateTimeOffset.UtcNow - session.OwnersFetchedAt < TimeSpan.FromMinutes(5))
        {
            return cached;
        }

        try
        {
            var owners = await api.GetFromJsonAsync<List<PlatformOwnerDto>>("api/platform/owners") ?? [];
            session.Owners = owners;
            session.OwnersFetchedAt = DateTimeOffset.UtcNow;
        }
        catch (Exception ex)
        {
            // Fail-closed on missing data but keep the cached list usable while
            // the backend hiccups — an empty + stale-free state would lock out
            // the platform admin itself.
            logger.LogWarning(ex, "Failed to refresh platform owners");
            if (session.Owners is null)
            {
                session.Owners = [];
                session.OwnersFetchedAt = DateTimeOffset.UtcNow;
            }
        }

        return session.Owners!;
    }

    /// <summary>Executes one menu action per callback payload.</summary>
    /// <param name="cb">Callback query from an inline button.</param>
    private async Task HandleCallbackAsync(CallbackQuery cb)
    {
        var chatId = cb.Message!.Chat.Id;
        var messageId = cb.Message!.MessageId;
        var data = cb.Data ?? string.Empty;

        try
        {
            var parts = data.Split(':');

            switch (parts[0])
            {
                case "bots":
                    await ShowGroupsSummaryAsync(chatId, messageId);
                    break;

                case "botlist":
                    await ShowGroupsListAsync(chatId, messageId, Math.Max(0, int.Parse(parts[1])));
                    break;

                case "g": // g:{adminBotId}
                    await ShowGroupDetailAsync(chatId, messageId, Guid.Parse(parts[1]));
                    break;

                case "bv": // bv:{a|c}:{botId}
                    await ShowBotToggleAsync(chatId, messageId, parts[1], Guid.Parse(parts[2]));
                    break;

                case "tg": // tg:{a|c}:{botId}:{0|1}
                    await ToggleBotAsync(chatId, messageId, parts[1], Guid.Parse(parts[2]),
                        parts[3] == "1" ? BotInstanceStatus.Active : BotInstanceStatus.Deactivated);
                    break;

                case "sb": // sb:{adminBotId}
                    session.Pending = null;
                    await ShowSubscriptionMenuAsync(chatId, messageId, Guid.Parse(parts[1]));
                    break;

                case "rn":
                    await ShowRenewPlansAsync(chatId, messageId, Guid.Parse(parts[1]));
                    break;

                case "rg": // rg:{adminBotId}:{planCode}
                    await RenewWithPlanAsync(chatId, messageId, Guid.Parse(parts[1]), parts[2]);
                    break;

                case "ad": // ad:{adminBotId}:{up|down}
                    await ShowAdjustKindsAsync(chatId, messageId, Guid.Parse(parts[1]), parts[2]);
                    break;

                case "adk": // adk:{adminBotId}:{up|down}:{days|events|participants}
                    await PromptForAmountAsync(chatId, messageId, Guid.Parse(parts[1]), parts[2], parts[3]);
                    break;

                case "cx":
                    session.Pending = null;
                    session.PendingOwnerInvite = null;
                    await ShowSubscriptionMenuAsync(chatId, messageId, Guid.Parse(parts[1]));
                    break;

                case "plans":
                    await ShowPlansAsync(chatId, messageId);
                    break;

                case "set":
                    session.PendingOwnerInvite = session.PendingOwnerInvite?.ChatId == chatId
                        ? session.PendingOwnerInvite
                        : null;
                    await ShowSettingsMenuAsync(chatId, messageId);
                    break;

                case "ox": // G2: settings → registrations-after-expiry status
                    await ShowRegAfterExpiryAsync(chatId, messageId);
                    break;

                case "oxt": // oxt:{0|1} — toggle Registrations.AfterExpiry
                    await RegAfterExpiryToggleAsync(chatId, messageId, parts[1] == "1");
                    break;

                case "ow":
                    await ShowOwnersAsync(chatId, messageId);
                    break;

                case "owa": // settings → owner admins → add (id → username wizard)
                    await PromptOwnerAddAsync(chatId, messageId);
                    break;

                case "owt": // owt:{telegramUserId}:{0|1}
                    await OwnerToggleAsync(chatId, messageId, long.Parse(parts[1]), parts[2] == "1");
                    break;

                case "back":
                    await ShowMainMenuAsync(chatId, messageId);
                    break;

                default:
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

    // ─── Views (all via edit-in-place; a new message only when the edit fails) ──

    private async Task ShowMainMenuAsync(long chatId, long messageId)
    {
        await EditAsync(chatId, messageId,
            "🛠 پنل مدیریت پلتفرم (منوی پایین چت هم فعال است)",
            new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData("🤖 ربات‌های مشتری", "bots")],
                [InlineKeyboardButton.WithCallbackData("💳 پلن‌ها", "plans")],
            ]));
    }

    private async Task ShowGroupsSummaryAsync(long chatId, long? messageId)
    {
        var groups = await GetGroupsAsync();
        var ended = groups.Where(PlanEnded).Select(g => g.AdminBotId).ToHashSet();
        var active = groups.Count(g => g.AdminBotStatus == BotInstanceStatus.Active && !ended.Contains(g.AdminBotId));
        var deactivated = groups.Count(g => g.AdminBotStatus == BotInstanceStatus.Deactivated);

        var kb = new List<InlineKeyboardButton[]>();
        foreach (var chunk in groups.Select(g => InlineKeyboardButton.WithCallbackData(
                     $"{StatusEmoji(g, ended)} مجموعه {g.CustomerUsername}", $"g:{g.AdminBotId}")).Chunk(2))
        {
            kb.Add(chunk);
        }
        kb.Add([InlineKeyboardButton.WithCallbackData("↻ لیست کامل", "botlist:0")]);

        await RenderAsync(chatId, messageId,
            $"🤖 مجموعه‌ها\n✅ فعال: {active}\n🔴 غیرفعال: {deactivated}\n⏰ پلن تمام‌شده: {ended.Count}",
            new InlineKeyboardMarkup(kb));
    }

    private async Task ShowGroupsListAsync(long chatId, long messageId, int page)
    {
        var groups = await GetGroupsAsync();
        var pageSize = 10;
        var pages = Math.Max(1, (int)Math.Ceiling(groups.Count / (double)pageSize));
        page = Math.Clamp(page, 0, pages - 1);

        var kb = new List<InlineKeyboardButton[]>();
        foreach (var g in groups.Skip(page * pageSize).Take(pageSize))
        {
            kb.Add([InlineKeyboardButton.WithCallbackData(
                $"👥 مجموعه {g.CustomerUsername} ({g.PlanName ?? "—"})", $"g:{g.AdminBotId}")]);
        }

        if (pages > 1)
        {
            var nav = new List<InlineKeyboardButton>();
            if (page > 0) nav.Add(InlineKeyboardButton.WithCallbackData("◀️", $"botlist:{page - 1}"));
            nav.Add(InlineKeyboardButton.WithCallbackData($"صفحه {page + 1}/{pages}", "noop"));
            if (page < pages - 1) nav.Add(InlineKeyboardButton.WithCallbackData("▶️", $"botlist:{page + 1}"));
            kb.Add([.. nav]);
        }

        kb.Add([InlineKeyboardButton.WithCallbackData("🏠 منو", "back:main")]);

        await EditAsync(chatId, messageId,
            groups.Count == 0 ? "هنوز مجموعه‌ای ثبت نشده است." : "👥 انتخاب مجموعه:",
            new InlineKeyboardMarkup(kb));
    }

    private async Task ShowGroupDetailAsync(long chatId, long messageId, Guid adminBotId)
    {
        var g = (await GetGroupsAsync()).FirstOrDefault(x => x.AdminBotId == adminBotId);
        if (g is null)
        {
            await EditAsync(chatId, messageId, "مجموعه یافت نشد.", BackToGroupsKb());
            return;
        }

        var ended = PlanEnded(g);
        var text =
            $"👥 مجموعه {g.CustomerUsername}\n\n" +
            $"💳 پلن: {g.PlanName ?? "—"} — " + (ended ? "⏰ تمام‌شده" : SubStatus(g.SubscriptionStatus)) + "\n" +
            (g.SubscriptionStartsAt is null ? "" : $"تاریخ شروع پلن: {Fmt(g.SubscriptionStartsAt)}\n") +
            (g.SubscriptionEndsAt is null ? "" : $"تاریخ پایان پلن: {Fmt(g.SubscriptionEndsAt)}\n") +
            $"📅 رویدادهای برگزارشده در این دوره: {g.PeriodEventsHeld}\n" +
            $"👥 ثبت‌نامی‌های این دوره: {g.PeriodConfirmedParticipants}";

        var kb = new List<InlineKeyboardButton[]>();
        kb.Add([InlineKeyboardButton.WithCallbackData(
            $"🤖 کلاینت @{g.ClientBotUsername ?? "—"} {BotStatusEmoji(g.ClientBotStatus)}",
            g.ClientBotId is null ? "noop" : $"bv:c:{g.ClientBotId}")]);
        kb.Add([InlineKeyboardButton.WithCallbackData(
            $"🤖 ادمین @{g.AdminBotUsername} {BotStatusEmoji(g.AdminBotStatus)}",
            $"bv:a:{g.AdminBotId}")]);
        kb.Add([InlineKeyboardButton.WithCallbackData("💳 اشتراک", $"sb:{g.AdminBotId}")]);
        kb.Add([InlineKeyboardButton.WithCallbackData("◀️ بازگشت", "botlist:0")]);

        await EditAsync(chatId, messageId, text, new InlineKeyboardMarkup(kb));
    }

    private async Task ShowBotToggleAsync(long chatId, long messageId, string side, Guid botId)
    {
        var groups = await GetGroupsAsync();
        var g = side == "a"
            ? groups.FirstOrDefault(x => x.AdminBotId == botId)
            : groups.FirstOrDefault(x => x.ClientBotId == botId);
        if (g is null)
        {
            await EditAsync(chatId, messageId, "مجموعه یافت نشد.", BackToGroupsKb());
            return;
        }

        var isAdmin = side == "a";
        var username = isAdmin ? g.AdminBotUsername : g.ClientBotUsername;
        var status = isAdmin ? g.AdminBotStatus : g.ClientBotStatus;
        var active = status == BotInstanceStatus.Active;

        var text = $"🤖 ربات @{username}\nوضعیت فعلی: " + (active ? "✅ فعال" : "⛔️ غیرفعال");
        var kb = new InlineKeyboardMarkup([
            [active
                ? InlineKeyboardButton.WithCallbackData("⛔️ غیرفعال کن", $"tg:{side}:{botId}:0")
                : InlineKeyboardButton.WithCallbackData("✅ فعال کن", $"tg:{side}:{botId}:1")],
            [InlineKeyboardButton.WithCallbackData("◀️ بازگشت به مجموعه", $"g:{g.AdminBotId}")],
        ]);

        await EditAsync(chatId, messageId, text, kb);
    }

    private async Task ToggleBotAsync(long chatId, long messageId, string side, Guid botId, BotInstanceStatus target)
    {
        var response = await api.PatchAsync($"api/platform/bots/{botId}/status",
            JsonContent.Create(new { Status = (int)target }));
        response.EnsureSuccessStatusCode();

        var groups = await GetGroupsAsync();
        var g = side == "a"
            ? groups.First(x => x.AdminBotId == botId)
            : groups.First(x => x.ClientBotId == botId);
        var isAdmin = side == "a";
        var username = isAdmin ? g.AdminBotUsername : g.ClientBotUsername;
        var nowActive = target == BotInstanceStatus.Active;

        await EditAsync(chatId, messageId,
            $"🤖 ربات @{username}\nوضعیت جدید: " + (nowActive ? "✅ فعال شد" : "⛔️ غیرفعال شد"),
            new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData("↻ وضعیت فعلی", $"bv:{side}:{botId}")],
                [InlineKeyboardButton.WithCallbackData("◀️ بازگشت به مجموعه", $"g:{g.AdminBotId}")],
            ]));
    }

    private async Task ShowSubscriptionMenuAsync(long chatId, long messageId, Guid adminBotId)
    {
        var g = (await GetGroupsAsync()).FirstOrDefault(x => x.AdminBotId == adminBotId);
        if (g is null)
        {
            await EditAsync(chatId, messageId, "مجموعه یافت نشد.", BackToGroupsKb());
            return;
        }

        var text =
            $"💳 اشتراک مجموعه {g.CustomerUsername}\n\n" +
            $"پلن فعلی: {g.PlanName ?? "—"}\n" +
            "وضعیت: " + (PlanEnded(g) ? "⏰ تمام‌شده" : SubStatus(g.SubscriptionStatus)) + "\n" +
            (g.SubscriptionEndsAt is null ? "" : $"پایان دوره: {Fmt(g.SubscriptionEndsAt)}");

        await EditAsync(chatId, messageId, text,
            new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData("🔁 تمدید", $"rn:{g.AdminBotId}")],
                [InlineKeyboardButton.WithCallbackData("➕ افزایش اشتراک", $"ad:{g.AdminBotId}:up")],
                [InlineKeyboardButton.WithCallbackData("➖ کاهش اشتراک", $"ad:{g.AdminBotId}:down")],
                [InlineKeyboardButton.WithCallbackData("◀️ بازگشت به مجموعه", $"g:{g.AdminBotId}")],
            ]));
    }

    private async Task ShowRenewPlansAsync(long chatId, long messageId, Guid adminBotId)
    {
        var plans = await api.GetFromJsonAsync<List<PlanRowDto>>("api/platform/plans") ?? [];
        var selectable = plans.Where(p => p.IsActive).ToList();

        var kb = new List<InlineKeyboardButton[]>();
        foreach (var p in selectable)
        {
            kb.Add([InlineKeyboardButton.WithCallbackData(
                $"💳 {p.Name} — {Money(p.PriceRial)} / {p.BillingPeriodDays} روز", $"rg:{adminBotId}:{p.Code}")]);
        }
        kb.Add([InlineKeyboardButton.WithCallbackData("◀️ بازگشت", $"sb:{adminBotId}")]);

        await EditAsync(chatId, messageId,
            selectable.Count == 0 ? "پلن فعالی برای تمدید وجود ندارد." : "🔁 تمدید با کدام پلن؟",
            new InlineKeyboardMarkup(kb));
    }

    private async Task RenewWithPlanAsync(long chatId, long messageId, Guid adminBotId, string planCode)
    {
        var response = await api.PostAsJsonAsync("api/platform/subscriptions",
            new { BotInstanceId = adminBotId, PlanCode = planCode });
        response.EnsureSuccessStatusCode();

        var sub = await response.Content.ReadFromJsonAsync<SubscriptionDto>();

        await EditAsync(chatId, messageId,
            $"✅ تمدید شد: {sub?.PlanName}\nپایان دوره جدید: {Fmt(sub?.EndsAt)}",
            new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData("💳 منوی اشتراک", $"sb:{adminBotId}")],
                [InlineKeyboardButton.WithCallbackData("◀️ بازگشت به مجموعه", $"g:{adminBotId}")],
            ]));
    }

    private async Task ShowAdjustKindsAsync(long chatId, long messageId, Guid adminBotId, string direction)
    {
        var icon = direction == "up" ? "➕" : "➖";
        await EditAsync(chatId, messageId,
            $"{icon} کدام سهمیه را {(direction == "up" ? "افزایش" : "کاهش")} می‌دهید؟",
            new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData("⏳ روز", $"adk:{adminBotId}:{direction}:days")],
                [InlineKeyboardButton.WithCallbackData("📅 تعداد رویداد", $"adk:{adminBotId}:{direction}:events")],
                [InlineKeyboardButton.WithCallbackData("👥 تعداد ثبت‌نامی", $"adk:{adminBotId}:{direction}:participants")],
                [InlineKeyboardButton.WithCallbackData("◀️ بازگشت", $"sb:{adminBotId}")],
            ]));
    }

    private async Task PromptForAmountAsync(long chatId, long messageId, Guid adminBotId, string direction, string kind)
    {
        var kindTitle = kind switch { "days" => "روز", "events" => "رویداد", _ => "ثبت‌نامی" };

        session.Pending = new PendingAdjustment
        {
            AdminBotId = adminBotId,
            Direction = direction,
            Kind = kind,
            ChatId = chatId,
            PromptMessageId = messageId
        };

        await EditAsync(chatId, messageId,
            direction == "up"
                ? $"➕ تعداد {kindTitle} موردنظر برای افزایش را بفرست (فقط عدد):"
                : $"➖ تعداد {kindTitle} موردنظر برای کاهش را بفرست (فقط عدد):",
            new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData("✖️ انصراف", $"cx:{adminBotId}")],
            ]));
    }

    /// <summary>Applies the awaited numeric input to the quota endpoint.</summary>
    private async Task ApplyPendingNumberAsync(long chatId, PendingAdjustment pending, string raw)
    {
        var amount = ParseFlexibleInt(raw);
        session.Pending = null;

        if (amount is null or <= 0)
        {
            session.Pending = new PendingAdjustment
            {
                AdminBotId = pending.AdminBotId,
                Direction = pending.Direction,
                Kind = pending.Kind,
                ChatId = chatId,
                PromptMessageId = pending.PromptMessageId
            };
            await bot.SendMessage(chatId, "⛔️ فقط عدد صحیح مثبت بفرست (یا /cancel):");
            return;
        }

        var delta = pending.Direction == "up" ? amount.Value : -amount.Value;
        var (days, events, participants) = pending.Kind switch
        {
            "days" => ((long)delta, 0L, 0L),
            "events" => (0L, (long)delta, 0L),
            _ => (0L, 0L, (long)delta)
        };

        var response = await api.PatchAsync(
            $"api/platform/subscriptions/{pending.AdminBotId}/quota",
            JsonContent.Create(new { DaysDelta = days, EventsDelta = events, ParticipantsDelta = participants }));
        response.EnsureSuccessStatusCode();

        var quota = await response.Content.ReadFromJsonAsync<SubscriptionQuotaDto>();
        var kindTitle = pending.Kind switch { "days" => "روز", "events" => "رویداد", _ => "ثبت‌نامی" };

        await EditAsync(chatId, pending.PromptMessageId,
            (pending.Direction == "up" ? "✅ افزایش اعمال شد" : "✅ کاهش اعمال شد") +
            $": {kindTitle} {amount.Value}\n" +
            (quota is null ? "" : $"پایان دوره: {Fmt(quota.EndsAt)}"),
            new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData("💳 منوی اشتراک", $"sb:{pending.AdminBotId}")],
                [InlineKeyboardButton.WithCallbackData("◀️ بازگشت به مجموعه", $"g:{pending.AdminBotId}")],
            ]));
    }

    // ─── Settings (sub-menu of the bottom keyboard, spec: owner access) ──────

    private async Task ShowSettingsMenuAsync(long chatId, long? messageId)
    {
        await RenderAsync(chatId, messageId,
            "⚙️ تنظیمات پلتفرم",
            new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData("👥 ادمین‌های اونر", "ow")],
                // G2 — platform-wide toggle for registrations after full expiry:
                [InlineKeyboardButton.WithCallbackData("🔓 امکان ثبت‌نام پس از انقضا", "ox")],
                [InlineKeyboardButton.WithCallbackData("◀️ بازگشت", "back:main")],
            ]));
    }

    // ─── G2: Registrations.AfterExpiry (option status view + toggle) ────────

    private async Task ShowRegAfterExpiryAsync(long chatId, long? messageId)
    {
        var value = await api.GetFromJsonAsync<PlatformSettingDto>(
            "api/platform/settings/registrations-after-expiry");
        var allowed = value?.Value == "allowed"; // missing row → default (blocked)

        var kb = new List<InlineKeyboardButton[]>
        {
            new[] { InlineKeyboardButton.WithCallbackData(
                allowed ? "⚫️ خاموش کن" : "🔓 روشن کن", $"oxt:{(allowed ? 0 : 1)}") },
            new[] { InlineKeyboardButton.WithCallbackData("↻ وضعیت فعلی", "ox") },
            new[] { InlineKeyboardButton.WithCallbackData("◀️ تنظیمات", "set") },
        };

        await RenderAsync(chatId, messageId,
            "🔓 امکان ثبت‌نام پس از انقضا\n" +
            "وضعیت فعلی: " + (allowed ? "✅ فعال" : "⚫️ غیرفعال") + "\n\n" +
            "روشن = مشتری‌ها حتی بعد از پایانِ کامل اشتراک مجموعه، در رویدادهای جاری ثبت‌نام می‌کنند.\n" +
            "خاموش = ثبت‌نام پس از انقضای کامل اشتراک بسته است. دورهٔ لطف همیشه باز است.",
            new InlineKeyboardMarkup(kb));
    }

    private async Task RegAfterExpiryToggleAsync(long chatId, long messageId, bool allow)
    {
        var response = await api.PutAsJsonAsync(
            "api/platform/settings/registrations-after-expiry",
            new { Value = allow ? "allowed" : "blocked" });
        response.EnsureSuccessStatusCode();

        await EditAsync(chatId, messageId,
            allow
                ? "ثبت‌نام پس از انقضا: ✅ روشن شد"
                : "ثبت‌نام پس از انقضا: ⚫️ خاموش شد",
            new InlineKeyboardMarkup([
                new[] { InlineKeyboardButton.WithCallbackData("↻ وضعیت فعلی", "ox") },
                new[] { InlineKeyboardButton.WithCallbackData("◀️ تنظیمات", "set") },
            ]));
    }

    private async Task ShowOwnersAsync(long chatId, long? messageId)
    {
        session.OwnersFetchedAt = default; // force a fresh fetch for live state
        var owners = await GetOwnersAsync();

        var kb = new List<InlineKeyboardButton[]>();
        foreach (var o in owners)
        {
            var label = $"{(o.IsActive ? "🟢" : "⚫️")} @{(string.IsNullOrWhiteSpace(o.Username) ? o.TelegramUserId : o.Username)}";
            kb.Add([InlineKeyboardButton.WithCallbackData(label, $"owt:{o.TelegramUserId}:{(o.IsActive ? 0 : 1)}")]);
        }
        kb.Add([InlineKeyboardButton.WithCallbackData("➕ افزودن ادمین", "owa")]);
        kb.Add([InlineKeyboardButton.WithCallbackData("◀️ بازگشت", "set")]);

        await RenderAsync(chatId, messageId,
            owners.Count == 0
                ? "هنوز ادمینی برای ربات اونر ثبت نشده است."
                : $"👥 ادمین‌های ربات اونر ({owners.Count(o => o.IsActive)} فعال)\nلمس کن تا فعال/غیرفعال شود:",
            new InlineKeyboardMarkup(kb));
    }

    private async Task PromptOwnerAddAsync(long chatId, long messageId)
    {
        session.PendingOwnerInvite = new PendingOwnerInvite
        {
            ChatId = chatId,
            PromptMessageId = messageId
        };

        await EditAsync(chatId, messageId,
            "➕ شناسه عددی (Telegram ID) ادمین جدید را بفرست:",
            new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData("✖️ انصراف", "ow")],
            ]));
    }

    /// <summary>Runs the two-step owner-invite wizard (numeric id → optional @username).</summary>
    private async Task HandlePendingOwnerInviteAsync(long chatId, string raw)
    {
        var invite = session.PendingOwnerInvite!;
        if (raw is "/cancel" or "لغو ❌")
        {
            session.PendingOwnerInvite = null;
            await bot.SendMessage(chatId, "❌ افزودن لغو شد.");
            return;
        }

        // Step 1: numeric Telegram id.
        if (invite.TelegramUserId is null)
        {
            var id = ParseFlexibleInt(raw);
            if (id is null or <= 0)
            {
                await bot.SendMessage(chatId, "⛔️ فقط شناسه عددی صحیح بفرست (یا /cancel):");
                return;
            }

            invite.TelegramUserId = id.Value;
            await bot.SendMessage(chatId, "🔗 یوزرنیم ادمین جدید را بفرست (بدون @) — یا «رد» برای رد کردن:");
            return;
        }

        // Step 2: username (optional).
        var username = raw is "رد" or "رد کردن" ? string.Empty : raw.TrimStart('@').Trim();
        var displayName = string.IsNullOrWhiteSpace(username) ? invite.TelegramUserId.ToString() : username;

        try
        {
            var response = await api.PostAsJsonAsync("api/platform/owners", new
            {
                TelegramUserId = invite.TelegramUserId,
                Username = username,
                DisplayName = displayName
            });
            response.EnsureSuccessStatusCode();

            session.PendingOwnerInvite = null;
            session.OwnersFetchedAt = default; // refresh allow-list

            var owner = await response.Content.ReadFromJsonAsync<PlatformOwnerDto>();
            await EditAsync(chatId, invite.PromptMessageId,
                $"✅ ادمین اضافه شد: @{owner?.Username ?? owner?.TelegramUserId.ToString()}",
                new InlineKeyboardMarkup([
                    [InlineKeyboardButton.WithCallbackData("👥 ادمین‌های اونر", "ow")],
                    [InlineKeyboardButton.WithCallbackData("◀️ تنظیمات", "set")],
                ]));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Owner invite failed");
            await bot.SendMessage(chatId, $"⛔️ افزودن ناموفق: {ex.Message}");
        }
    }

    private async Task OwnerToggleAsync(long chatId, long messageId, long telegramUserId, bool isActive)
    {
        var owners = await GetOwnersAsync();
        var owner = owners.FirstOrDefault(o => o.TelegramUserId == telegramUserId);
        if (owner is null)
        {
            await EditAsync(chatId, messageId, "ادمین یافت نشد.", new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData("◀️ بازگشت", "ow")],
            ]));
            return;
        }

        var response = await api.PatchAsync($"api/platform/owners/{owner.Id}",
            JsonContent.Create(new { IsActive = isActive }));
        response.EnsureSuccessStatusCode();

        session.OwnersFetchedAt = default; // live state next render

        await EditAsync(chatId, messageId,
            $"🤖 @{owner.Username}\nوضعیت جدید: " + (isActive ? "✅ فعال شد" : "⚫️ غیرفعال شد"),
            new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData("👥 ادمین‌های اونر", "ow")],
                [InlineKeyboardButton.WithCallbackData("◀️ تنظیمات", "set")],
            ]));
    }

    /// <summary>Lists every plan read-only with price/period details.</summary>
    private async Task ShowPlansAsync(long chatId, long? messageId)
    {
        var plans = await api.GetFromJsonAsync<List<PlanRowDto>>("api/platform/plans") ?? [];

        var lines = plans.Select(p =>
            $"{(p.IsActive ? "🟢" : "⚫️")} {p.Name} ({p.Code}) — {Money(p.PriceRial)} / {p.BillingPeriodDays} روز")
            .ToList();

        await RenderAsync(chatId, messageId,
            plans.Count == 0 ? "پلنی تعریف نشده است." : "💳 پلن‌ها:\n" + string.Join("\n", lines),
            new InlineKeyboardMarkup([[InlineKeyboardButton.WithCallbackData("🏠 منو", "back:main")]]));
    }

    // ─── Helpers ────────────────────────────────────────────────────────────

    /// <summary>Edits the message when one exists, otherwise sends a fresh message (bottom-menu entry points).</summary>
    private async Task RenderAsync(long chatId, long? messageId, string text, InlineKeyboardMarkup? replyMarkup)
    {
        if (messageId is { } mid)
        {
            await EditAsync(chatId, mid, text, replyMarkup);
            return;
        }

        try
        {
            await bot.SendMessage(chatId, text, replyMarkup: replyMarkup);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Owner bot fresh send failed");
            await bot.SendMessage(chatId, "⛔️ خطا در ارسال پیام");
        }
    }

    /// <summary>Edits in place; falls back to delete+fresh-send when the edit fails (stale message).</summary>
    private async Task EditAsync(long chatId, long messageId, string text, InlineKeyboardMarkup? replyMarkup)
    {
        try
        {
            await bot.EditMessageText(chatId, (int)messageId, text, replyMarkup: replyMarkup);
        }
        catch
        {
            try
            {
                await bot.DeleteMessage(chatId, (int)messageId);
            }
            catch
            {
                // Stale/deleted message — ignore, send a fresh one.
            }
            await bot.SendMessage(chatId, text, replyMarkup: replyMarkup);
        }
    }

    private async Task<List<BotGroupOverviewDto>> GetGroupsAsync()
    {
        return await api.GetFromJsonAsync<List<BotGroupOverviewDto>>("api/platform/bots/overview") ?? [];
    }

    private static InlineKeyboardMarkup BackToGroupsKb() =>
        new([[InlineKeyboardButton.WithCallbackData("◀️ بازگشت", "botlist:0")]]);

    private static bool PlanEnded(BotGroupOverviewDto g) =>
        (g.SubscriptionEndsAt is { } t && t <= DateTimeOffset.UtcNow) ||
        g.SubscriptionStatus == SubscriptionStatus.Expired;

    private static string StatusEmoji(BotGroupOverviewDto g, HashSet<Guid> ended) =>
        g.AdminBotStatus == BotInstanceStatus.Deactivated ? "🔴"
        : ended.Contains(g.AdminBotId) ? "⏰"
        : "🟢";

    private static string SubStatus(SubscriptionStatus? status) => status switch
    {
        SubscriptionStatus.Active => "🟢 فعال",
        SubscriptionStatus.GracePeriod => "🟡 دوره مهلت",
        SubscriptionStatus.Expired => "🔴 منقضی",
        SubscriptionStatus.Disabled => "⚫️ غیرفعال",
        _ => "—"
    };

    private static string BotStatusEmoji(BotInstanceStatus? status) =>
        status == BotInstanceStatus.Active ? "✅" : "⛔️";

    private static string Fmt(DateTimeOffset? t)
    {
        if (t is null) return "—";
        var cal = new System.Globalization.PersianCalendar();
        var local = t.Value.LocalDateTime;
        return $"{cal.GetYear(local):0000}/{cal.GetMonth(local):00}/{cal.GetDayOfMonth(local):00}";
    }

    private static string Money(long rial) => rial.ToString("N0");

    /// <summary>Parses Latin AND Persian/Arabic digits into a long.</summary>
    private static long? ParseFlexibleInt(string raw)
    {
        var sb = new StringBuilder();
        foreach (var ch in raw.Trim())
        {
            sb.Append(ch switch
            {
                >= '۰' and <= '۹' => (char)('0' + (ch - '۰')),
                >= '٠' and <= '٩' => (char)('0' + (ch - '٠')),
                _ => ch
            });
        }
        return long.TryParse(sb.ToString(), out var value) ? value : null;
    }
}

/// <summary>Minimal plan projection for owner-bot menus (mirrors PlanWithFeaturesDto JSON).</summary>
public sealed record PlanRowDto(
    Guid Id,
    string Name,
    string Code,
    long PriceRial,
    int BillingPeriodDays,
    PlanType Type,
    bool IsActive);
