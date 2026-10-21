using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using RooyanEventHandler.Contracts.Platform;
using RooyanEventHandler.ServiceOwnerBot;
using Telegram.Bot;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.ServiceOwnerBot.Tests;

/// <summary>
/// Owner-bot behavioral suite (Suite A): the platform-owner allow-list gate,
/// the mixed-UI bottom keyboard («⚙️ تنظیمات»), the settings → owner-admins
/// sub-menus, and the Telegram 64-byte callback-data invariant
/// (BUTTON_DATA_INVALID refusals).
/// </summary>
public sealed class OwnerMenuSuite : IDisposable
{
    private const long Owner1 = 8870350101; // @Rouyan_support (seeded)
    private const long Owner2 = 597797446;  // @Lockhid (seeded)

    private readonly FakeApiHandler _apiHandler;
    private readonly HttpClient _api;
    private readonly CaptureBotClient _bot;
    private readonly OwnerSession _session = new();

    public OwnerMenuSuite()
    {
        _apiHandler = new FakeApiHandler();
        _api = new HttpClient(_apiHandler)
        {
            BaseAddress = new Uri("http://backend/")
        };
        _api.DefaultRequestHeaders.Authorization = new("Bearer", "test-token");
        _bot = new CaptureBotClient();
    }

    private OwnerMenuHandler Handler() => new(
        _bot, _api, _session,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:Username"] = "test",
            ["Auth:Password"] = "test"
        }).Build(),
        NullLogger<OwnerMenuHandler>.Instance);

    private static Update TextUpdate(long userId, string text) => new()
    {
        Id = Random.Shared.Next(1, int.MaxValue),
        Message = new Message
        {
            Text = text,
            From = new User { Id = userId, FirstName = "T" },
            Chat = new Chat { Id = userId }
        }
    };

    private static Update CallbackUpdate(long userId, string data) => new()
    {
        Id = Random.Shared.Next(1, int.MaxValue),
        CallbackQuery = new CallbackQuery
        {
            Id = Guid.NewGuid().ToString("N"),
            From = new User { Id = userId, FirstName = "T" },
            Data = data,
            Message = new Message { Chat = new Chat { Id = userId } }
        }
    };

    private void SeedOwners()
    {
        _apiHandler.Owners.Clear();
        _apiHandler.Owners.Add(
            new PlatformOwnerDto(Guid.NewGuid(), Owner1, "Rouyan_support", "پشتیبانی رویان", true));
        _apiHandler.Owners.Add(
            new PlatformOwnerDto(Guid.NewGuid(), Owner2, "Lockhid", "Lockhid", true));
    }

    // ---- A1: allow-list gate ---------------------------------------------------------------

    [Fact]
    public async Task UnauthorizedUser_GetsDenied_AndNoApiMutation()
    {
        SeedOwners();

        await Handler().HandleAsync(TextUpdate(1111, "/start"));
        await Handler().HandleAsync(CallbackUpdate(1111, "ow"));

        // Extra owner-list traffic comes only from the "ow" denial fetch.
        Assert.True(_apiHandler.Requests.Count(r =>
            r.Method == "GET" && r.Path.EndsWith("api/platform/owners")) >= 1);
        Assert.False(_apiHandler.Requests.Any(r => r.Method == "POST" || r.Method == "PATCH"));
        Assert.Equal("⛔️ این ربات مخصوص مدیران پلتفرم است.", _bot.Texts.Single());
    }

    [Fact]
    public async Task SeededOwner_CanEnterMainMenu_WithSettingsButton()
    {
        SeedOwners();
        await Handler().HandleAsync(TextUpdate(Owner1, "/start"));

        Assert.DoesNotContain(_bot.Texts, t => t.Contains("مخصوص")); // no denial text
        var keyboard = _bot.ReplyKeyboards.Single();
        Assert.Contains("⚙️ تنظیمات", keyboard);
        Assert.Contains("🤖 مشتریان", keyboard);
        Assert.Contains("💳 پلن‌ها", keyboard);
    }

    [Fact]
    public async Task DeactivatedOwner_IsDeniedLikeStranger()
    {
        _apiHandler.Owners.Clear();
        _apiHandler.Owners.Add(
            new PlatformOwnerDto(Guid.NewGuid(), Owner1, "Rouyan_support", "پشتیبانی رویان", false));
        _apiHandler.Owners.Add(
            new PlatformOwnerDto(Guid.NewGuid(), Owner2, "Lockhid", "Lockhid", true));

        await Handler().HandleAsync(TextUpdate(Owner1, "/start"));

        Assert.Equal("⛔️ این ربات مخصوص مدیران پلتفرم است.", _bot.Texts.Single());
    }

    // ---- A2: settings sub-menu ----------------------------------------------------------

    [Fact]
    public async Task SettingsMenu_ShowsOwnerAdminsEntry_BackButton()
    {
        SeedOwners();
        await Handler().HandleAsync(CallbackUpdate(Owner1, "set"));

        var sent = _bot.LastInlineMessage;
        Assert.Contains("⚙️ تنظیمات پلتفرم", sent.Text);
        Assert.Contains(sent.InlineButtons, b => b.Text == "👥 ادمین‌های اونر" && b.CallbackData == "ow");
        Assert.Contains(sent.InlineButtons, b => b.Text == "◀️ بازگشت" && b.CallbackData == "back:main");
    }

    [Fact]
    public async Task OwnersList_ShowsToggleButtons_ExactSafeCallbackData()
    {
        SeedOwners();
        await Handler().HandleAsync(CallbackUpdate(Owner1, "ow"));

        var sent = _bot.LastInlineMessage;
        Assert.Contains("👥 ادمین‌های ربات اونر", sent.Text);

        var owner1 = sent.InlineButtons.Single(b => b.Text.Contains("Rouyan_support"));
        Assert.Equal($"owt:{Owner1}:0", owner1.CallbackData); // pressing deactivates
        var owner2 = sent.InlineButtons.Single(b => b.Text.Contains("Lockhid"));
        Assert.Equal($"owt:{Owner2}:0", owner2.CallbackData);

        Assert.Contains(sent.InlineButtons, b => b.Text == "➕ افزودن ادمین" && b.CallbackData == "owa");
        Assert.Contains(sent.InlineButtons, b => b.Text == "◀️ بازگشت" && b.CallbackData == "set");
    }

    // ---- A4: activation toggle -----------------------------------------------------------

    [Fact]
    public async Task ToggleOwner_PatchesIsActive_AndUpdatesView()
    {
        var owner1Id = Guid.NewGuid();
        _apiHandler.Owners.Clear();
        _apiHandler.Owners.Add(
            new PlatformOwnerDto(owner1Id, Owner1, "Rouyan_support", "پشتیبانی رویان", true));
        _apiHandler.Owners.Add(
            new PlatformOwnerDto(Guid.NewGuid(), Owner2, "Lockhid", "Lockhid", true));

        await Handler().HandleAsync(CallbackUpdate(Owner1, $"owt:{Owner1}:0"));

        var patch = _apiHandler.Requests.Single(r =>
            r.Method == "PATCH" && r.Path == $"api/platform/owners/{owner1Id}");
        using var body = JsonDocument.Parse(patch.Body);
        var prop = body.RootElement.EnumerateObject()
            .First(p => p.Name.Equals("isActive", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(JsonValueKind.False, prop.Value.ValueKind);

        Assert.Contains("غیرفعال شد", _bot.LastInlineMessage.Text);
    }

    [Fact]
    public async Task BackendRefusesLastActiveOwner_BotSurfacesError_NotSuccess()
    {
        var owner1Id = Guid.NewGuid();
        _apiHandler.Owners.Clear();
        _apiHandler.Owners.Add(
            new PlatformOwnerDto(owner1Id, Owner1, "Rouyan_support", "پشتیبانی رویان", true));
        _apiHandler.Owners.Add(
            new PlatformOwnerDto(Guid.NewGuid(), Owner2, "Lockhid", "Lockhid", true));
        _apiHandler.PatchConflict = true;

        await Handler().HandleAsync(CallbackUpdate(Owner1, $"owt:{Owner1}:0"));

        // The catch path answers the callback as failed and/or posts error text.
        Assert.True(_bot.Texts.Any(t => t.StartsWith("⛔️")) ||
                    _bot.AnsweredCallbackAlerts.Any(t => t.Contains("خطا")));
        _apiHandler.PatchConflict = false;
    }

    // ---- A5: owner-invite wizard ----------------------------------------------------------

    [Fact]
    public async Task OwnerInviteWizard_CollectsIdThenUsername_AndPostsOwner()
    {
        SeedOwners();
        await Handler().HandleAsync(CallbackUpdate(Owner1, "owa"));
        Assert.Contains("شناسه عددی", _bot.LastInlineMessage.Text);

        await Handler().HandleAsync(TextUpdate(Owner1, "1234567890"));
        Assert.Contains("یوزرنیم", _bot.Texts.Last());

        await Handler().HandleAsync(TextUpdate(Owner1, "@sara_admin"));

        var post = _apiHandler.Requests.Single(r =>
            r.Method == "POST" && r.Path == "api/platform/owners");
        using var body = JsonDocument.Parse(post.Body);
        Assert.Equal(1234567890, body.RootElement.GetProperty("telegramUserId").GetInt64());
        Assert.Equal("sara_admin", body.RootElement.GetProperty("username").GetString());
    }

    [Fact]
    public async Task OwnerInviteWizard_NonNumericId_IsRejectedWithoutPost()
    {
        SeedOwners();
        await Handler().HandleAsync(CallbackUpdate(Owner1, "owa"));
        await Handler().HandleAsync(TextUpdate(Owner1, "sara"));

        Assert.Contains("فقط شناسه عددی", _bot.Texts.Last());
        Assert.False(_apiHandler.Requests.Any(r => r.Method == "POST"));
    }

    [Fact]
    public async Task OwnerInviteWizard_CancelWipesPendingState()
    {
        SeedOwners();
        await Handler().HandleAsync(CallbackUpdate(Owner1, "owa"));
        await Handler().HandleAsync(TextUpdate(Owner1, "/cancel"));

        Assert.Contains("لغو شد", _bot.Texts.Last());
        await Handler().HandleAsync(TextUpdate(Owner1, "1234567890")); // no invite step active anymore

        // "/cancel" renders the main menu again; the id goes nowhere stale.
        Assert.False(_apiHandler.Requests.Any(r => r.Method == "POST"));
    }

    // ---- A6: BUTTON_DATA_INVALID invariant -------------------------------------------------

    [Fact]
    public async Task EveryRenderedInlineKeyboard_CallbackDataMax64Bytes()
    {
        SeedOwners();
        var handler = Handler();

        foreach (var update in new[]
                 {
                     TextUpdate(Owner1, "/start"),
                     TextUpdate(Owner1, "⚙️ تنظیمات"),
                     CallbackUpdate(Owner1, "set"),
                     CallbackUpdate(Owner1, "ow"),
                     CallbackUpdate(Owner1, "ox"),
                     CallbackUpdate(Owner1, "oxt:1"),
                     CallbackUpdate(Owner1, "plans"),
                     CallbackUpdate(Owner1, "owa")
                 })
        {
            await handler.HandleAsync(update);
        }

        Assert.Empty(_bot.OversizeCallbacks());
    }

    // ---- G2: registrations-after-expiry toggle -----------------------------------------

    [Fact]
    public async Task SettingsMenu_ShowsRegistrationsAfterExpiryEntry()
    {
        SeedOwners();
        await Handler().HandleAsync(CallbackUpdate(Owner1, "set"));

        var sent = _bot.LastInlineMessage;
        Assert.Contains(sent.InlineButtons,
            b => b.Text == "🔓 امکان ثبت‌نام پس از انقضا" && b.CallbackData == "ox");
    }

    [Fact]
    public async Task RegAfterExpiry_View_ShowsCurrentStatus_AndOffersTurnOn()
    {
        SeedOwners();
        _apiHandler.RegistrationsAfterExpiry = "blocked";

        await Handler().HandleAsync(CallbackUpdate(Owner1, "ox"));

        var sent = _bot.LastInlineMessage;
        Assert.Contains("وضعیت فعلی", sent.Text);
        Assert.Contains("غیرفعال", sent.Text);

        // Offer the OPPOSITE action of the current state.
        var toggle = sent.InlineButtons.Single(b => b.CallbackData is not null && b.CallbackData.StartsWith("oxt:"));
        Assert.Equal("oxt:1", toggle.CallbackData); // one press turns it ON
        Assert.Contains("وضعیت فعلی", sent.Text);
        Assert.Contains(sent.InlineButtons, b => b.CallbackData == "set"); // back to settings
    }

    [Fact]
    public async Task RegAfterExpiry_ToggleOn_PutsAllowedValue_AndConfirms()
    {
        SeedOwners();
        _apiHandler.RegistrationsAfterExpiry = "blocked";

        await Handler().HandleAsync(CallbackUpdate(Owner1, "oxt:1"));

        var put = _apiHandler.Requests.Single(r =>
            r.Method == "PUT" && r.Path == "api/platform/settings/registrations-after-expiry");
        using var body = JsonDocument.Parse(put.Body);
        var prop = body.RootElement.EnumerateObject().First(p => p.NameEquals("Value") ||
            p.Name.Equals("value", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("allowed", prop.Value.GetString());
        Assert.Equal("allowed", _apiHandler.RegistrationsAfterExpiry);

        Assert.Contains("روشن شد", _bot.LastInlineMessage.Text);
    }

    [Fact]
    public async Task RegAfterExpiry_ToggleOff_PutsBlockedValue()
    {
        SeedOwners();
        _apiHandler.RegistrationsAfterExpiry = "allowed";

        await Handler().HandleAsync(CallbackUpdate(Owner1, "oxt:0"));

        var put = _apiHandler.Requests.Single(r =>
            r.Method == "PUT" && r.Path == "api/platform/settings/registrations-after-expiry");
        using var body = JsonDocument.Parse(put.Body);
        var prop = body.RootElement.EnumerateObject()
            .First(p => p.Name.Equals("value", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("blocked", prop.Value.GetString());
        Assert.Contains("خاموش شد", _bot.LastInlineMessage.Text);
    }

    [Fact]
    public async Task RegAfterExpiry_StatusView_RoundTripsAfterToggle()
    {
        // Toggle then re-open the view: status must flip on screen.
        SeedOwners();
        _apiHandler.RegistrationsAfterExpiry = "blocked";
        await Handler().HandleAsync(CallbackUpdate(Owner1, "oxt:1"));
        await Handler().HandleAsync(CallbackUpdate(Owner1, "ox"));

        Assert.Contains("فعال", _bot.LastInlineMessage.Text);
        var toggle = _bot.LastInlineMessage.InlineButtons
            .Single(b => b.CallbackData is not null && b.CallbackData.StartsWith("oxt:"));
        Assert.Equal("oxt:0", toggle.CallbackData); // now offering to turn it OFF
    }

    // ---- A7: resilient update loop ----------------------------------------------------

    [Fact]
    public async Task BrokenBackend_DeniesInsteadOfCrashing_UpdateLoop()
    {
        _apiHandler.FailAll = true;
        await Handler().HandleAsync(TextUpdate(Owner1, "/start"));

        Assert.Equal("⛔️ این ربات مخصوص مدیران پلتفرم است.", _bot.Texts.Single());
        _apiHandler.FailAll = false;
    }

    public void Dispose()
    {
        _api.Dispose();
        _bot.Dispose();
    }
}

/// <summary>Synthetic backend listing platform owners and recording every call.</summary>
public sealed class FakeApiHandler : HttpMessageHandler
{
    public List<PlatformOwnerDto> Owners { get; } = [];

    public List<(string Method, string Path, string Body)> Requests { get; } = [];

    public bool PatchConflict { get; set; }

    public bool FailAll { get; set; }

    public string RegistrationsAfterExpiry { get; set; } = "blocked";

    public List<string> Statuses { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.PathAndQuery.Split('?')[0].TrimStart('/');
        var body = request.Content is null
            ? string.Empty
            : request.Content.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
        Requests.Add((request.Method.Method, path, body));

        var response = FailAll
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : RespondTo(request.Method.Method, path);
        Statuses.Add(((int)response.StatusCode + ":" + path));
        return Task.FromResult(response);
    }

    private HttpResponseMessage RespondTo(string method, string path)
    {
        if (path.EndsWith("api/platform/owners") && method == "GET")
        {
            return Json(Owners);
        }

        // G2: registrations-after-expiry toggle (GET status view, PUT with {value}).
        if (path.EndsWith("api/platform/settings/registrations-after-expiry") && method == "GET")
        {
            return Json(new PlatformSettingDto(RegistrationsAfterExpiry));
        }

        if (path.EndsWith("api/platform/settings/registrations-after-expiry") && method == "PUT")
        {
            using var put = JsonDocument.Parse(Requests[^1].Body);
            var prop = put.RootElement.EnumerateObject()
                .First(p => p.Name.Equals("value", StringComparison.OrdinalIgnoreCase));
            RegistrationsAfterExpiry = prop.Value.GetString() ?? "blocked";
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (path.EndsWith("api/platform/owners") && method == "POST")
        {
            using var parsed = JsonDocument.Parse(Requests[^1].Body);
            var dto = new PlatformOwnerDto(
                Guid.NewGuid(),
                parsed.RootElement.GetProperty("telegramUserId").GetInt64(),
                parsed.RootElement.GetProperty("username").GetString() ?? string.Empty,
                parsed.RootElement.GetProperty("displayName").GetString() ?? string.Empty,
                true);
            Owners.Add(dto);
            return Json(dto);
        }

        if (path.Contains("api/platform/owners/") && method == "PATCH")
        {
            if (PatchConflict)
            {
                return new HttpResponseMessage(HttpStatusCode.Conflict)
                {
                    Content = new StringContent(
                        "{\"code\":\"OwnerLastActive\",\"message\":\"آخرین ادمینِ فعال قابل غیرفعال‌سازی نیست.\"}",
                        Encoding.UTF8, "application/json")
                };
            }

            var id = Guid.Parse(path[(path.LastIndexOf('/') + 1)..]);
            var idx = Owners.FindIndex(o => o.Id == id);
            using var patch = JsonDocument.Parse(Requests[^1].Body);
            var prop = patch.RootElement.EnumerateObject()
                .First(p => p.Name.Equals("isActive", StringComparison.OrdinalIgnoreCase));
            var updated = Owners[idx] with { IsActive = prop.Value.GetBoolean() };
            Owners[idx] = updated;
            return Json(updated);
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static HttpResponseMessage Json(PlatformOwnerDto dto) => JsonBody(dto);

    private static HttpResponseMessage Json(PlatformSettingDto dto) => JsonBody(dto);

    private static HttpResponseMessage JsonBody(object dto) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            JsonSerializer.Serialize(dto, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            }),
            Encoding.UTF8, "application/json")
    };

    private static HttpResponseMessage Json(IReadOnlyList<PlatformOwnerDto> list) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            JsonSerializer.Serialize(list, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            }),
            Encoding.UTF8, "application/json")
    };
}

/// <summary>Fake ITelgramBotClient implementation: TelegramBotClient is not sealed
/// and SendRequest is virtual, so every extension method route lands here.</summary>
public sealed class CaptureBotClient : TelegramBotClient
{
    /// <summary>Every outgoing rendering, in order.</summary>
    public sealed record Outgoing(
        string Kind, string Text,
        InlineKeyboardMarkup? Inline, ReplyKeyboardMarkup? Reply);

    public CaptureBotClient() : base("123:FakeToken", new HttpClient(), CancellationToken.None)
    {
    }

    public List<Outgoing> Sent { get; } = [];

    public List<string> AnsweredCallbackIds { get; } = [];
    public List<string> AnsweredCallbackAlerts { get; } = [];

    /// <summary>Texts of user-facing send/edit calls.</summary>
    public List<string> Texts => Sent
        .Where(s => s.Kind is "send" or "edit")
        .Select(s => s.Text)
        .ToList();

    public InlineView LastInlineMessage
    {
        get
        {
            var last = Sent.Last(s => s.Kind == "edit" && s.Inline is not null);
            return new InlineView(last.Text, last.Inline!.InlineKeyboard.SelectMany(row => row)
                .Select(b => (b.Text, b.CallbackData)).ToList());
        }
    }

    public sealed record InlineView(string Text,
        IReadOnlyList<(string Text, string? CallbackData)> InlineButtons);

    /// <summary>Texts of the LAST reply-keyboard render (main menu).</summary>
    public List<string> ReplyKeyboards =>
        Sent.Where(s => s.Kind == "send" && s.Reply is not null)
            .Select(s => string.Join(" | ", s.Reply!.Keyboard.SelectMany(row => row)
                .Select(b => b.Text)))
            .ToList();

    public List<(string Text, string CallbackData)> OversizeCallbacks() =>
        Sent.SelectMany(s => s.Inline?.InlineKeyboard.SelectMany(row => row) ?? [])
            .Where(b => !string.IsNullOrEmpty(b.CallbackData)
                        && Encoding.UTF8.GetByteCount(b.CallbackData!) > 64)
            .Select(b => (b.Text, b.CallbackData!))
            .ToList();

    public override async Task<TResponse> SendRequest<TResponse>(
        Telegram.Bot.Requests.Abstractions.IRequest<TResponse> request,
        CancellationToken cancellationToken = default)
    {
        switch (request)
        {
            case SendMessageRequest send:
                Sent.Add(new Outgoing(
                    "send", send.Text,
                    send.ReplyMarkup as InlineKeyboardMarkup,
                    send.ReplyMarkup switch { ReplyKeyboardMarkup rk => rk, _ => null }));
                return (TResponse)(object)new Message();

            case EditMessageTextRequest edit:
                Sent.Add(new Outgoing(
                    "edit", edit.Text,
                    edit.ReplyMarkup as InlineKeyboardMarkup,
                    null));
                return (TResponse)(object)new Message();

            case DeleteMessageRequest:
                Sent.Add(new Outgoing("delete", string.Empty, null, null));
                return (TResponse)(object)true;

            case AnswerCallbackQueryRequest answer:
                AnsweredCallbackIds.Add(answer.CallbackQueryId);
                if (!string.IsNullOrEmpty(answer.Text))
                {
                    AnsweredCallbackAlerts.Add(answer.Text);
                }
                return (TResponse)(object)true;

            case SetWebhookRequest:
                return (TResponse)(object)true;

            default:
                throw new NotImplementedException($"Fake for {request.GetType().Name} missing");
        }
    }

    /// <summary>The suite disposes the HTTP client it owns; the fake bot is inert.</summary>
    public void Dispose()
    {
    }
}
