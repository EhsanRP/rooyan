using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RooyanEventHandler.Bot.Admin;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using RooyanEventHandler.Bot.Admin.UpdateHandlers;
using Telegram.Bot;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.Admin.Tests;

/// <summary>
/// Admin-bot behavioral suite (Suite B): the pending-payment card must show
/// leader + companions (F3), and a missing personal-discount target must
/// explain itself in Persian instead of a generic 404 (F2).
/// </summary>
public sealed class AdminPaymentFlowTests : IDisposable
{
    private const long AdminChat = 500;

    private readonly AdminFakeApiHandler _handler;
    private readonly HttpClient _http;
    private readonly AdminCaptureBot _bot;
    private readonly AdminConversationStore _store = new();

    public AdminPaymentFlowTests()
    {
        _handler = new AdminFakeApiHandler();
        _http = new HttpClient(_handler) { BaseAddress = new Uri("http://backend/") };
        _bot = new AdminCaptureBot();
    }

    private AdminDispatcher Dispatcher()
    {
        var config = new Holder();
        var api = new AdminApi(_http, config);
        var gate = new AdminGate(api);
        return new AdminDispatcher(_bot, api, _store, gate, NullLogger<AdminDispatcher>.Instance);
    }

    private static Update MessageUpdate(string text) => new()
    {
        Id = Random.Shared.Next(1, int.MaxValue),
        Message = new Message
        {
            Text = text,
            From = new User { Id = AdminChat, FirstName = "A" },
            Chat = new Chat { Id = AdminChat }
        }
    };

    [Fact]
    public async Task PendingPaymentCard_ShowsLeaderAndCompanions()
    {
        _handler.Pending = JsonSerializer.Serialize(new[]
        {
            new
            {
                paymentId = Guid.NewGuid(),
                registrationId = Guid.NewGuid(),
                eventId = Guid.NewGuid(),
                eventName = "کارگاه",
                amount = 2_000_000L,
                payerName = "Sara Ahmadi",
                payerTelegramUserId = 700L,
                submittedAt = DateTimeOffset.UtcNow,
                receiptFileCount = 2,
                participantCount = 4,
                mainParticipantName = "Ali Karimi",
                companionNames = new[] { "Reza Moradi", "Hana Nazari", "Sina Karami" }
            }
        }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        await Dispatcher().HandleAsync(MessageUpdate("💳 پرداخت‌ها"));

        var card = _bot.Texts.FirstOrDefault(t => t.Contains("کارگاه"));
        Assert.NotNull(card);
        Assert.Contains("۴ نفر", card);
        Assert.Contains("سرگروه: Ali Karimi", card);
        Assert.Contains("همراه‌ها: Reza Moradi", card);
    }

    // ---- F2: personal discounts ------------------------------------------------------------

    [Fact]
    public async Task PersonalDiscount_UnknownTarget_PersianExplainer_InsteadOfGeneric404()
    {
        _handler.PersonalPostStatus = HttpStatusCode.NotFound;

        var c = _store.For(AdminChat);
        c.DiscScope = 1;
        c.DiscCode = "SUMMER";
        c.DiscIsPercent = true;
        c.DiscValue = 10;
        c.Step = AdminStep.DiscTarget;

        await Dispatcher().HandleAsync(MessageUpdate("@nobody"));

        var sent = _bot.Texts.FirstOrDefault(t => t.Contains("استارت کرده باشد"));
        Assert.NotNull(sent);      // the WHY: user never started the client bot
        Assert.Contains("شناسه عددی", sent);

        var post = _handler.Requests.Single(r =>
            r.Method == "POST" && r.Path == "api/discounts/personal");
        Assert.Contains("nobody", post.Body);
    }

    [Fact]
    public async Task PersonalDiscount_KnownTarget_CreatesAndConfirms()
    {
        _handler.PersonalPostStatus = HttpStatusCode.OK;

        var c = _store.For(AdminChat);
        c.DiscScope = 1;
        c.DiscCode = "WINTER";
        c.DiscIsPercent = false;
        c.DiscValue = 50_000;
        c.Step = AdminStep.DiscTarget;

        await Dispatcher().HandleAsync(MessageUpdate("999888777"));

        Assert.Contains(_bot.Texts, t => t.Contains("کد تخفیف ساخته شد"));
    }

    public void Dispose()
    {
        _http.Dispose();
        _bot.Dispose();
    }
}

/// <summary>Holder stub for AdminApi's credential config.</summary>
file sealed class Holder : IConfigurationHolder
{
    public string ClientId => "test-client";
    public string ClientSecret => "test-secret";
    public string BotUsername => "test_admin_bot";
}

/// <summary>Synthetic backend for the admin-bot flows (extensible for other suites).</summary>
public class AdminFakeApiHandler : HttpMessageHandler
{
    public List<(string Method, string Path, string Query, string Body)> Requests { get; } = [];

    public string? Pending { get; set; }

    public HttpStatusCode PersonalPostStatus { get; set; } = HttpStatusCode.OK;

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.PathAndQuery.Split('?')[0].TrimStart('/');
        var body = request.Content is null
            ? string.Empty
            : request.Content.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
        Requests.Add((request.Method.Method, path, request.RequestUri!.Query, body));

        var custom = RespondCustom(request.Method.Method, path, request.RequestUri!.Query, body);
        if (custom is not null)
        {
            return Task.FromResult(custom);
        }

        var response = path.TrimStart('/').EndsWith("api/admin/me") && request.Method.Method == "GET"
            ? Json("{\"isAdmin\":true,\"role\":\"Admin\"}")
            : path.EndsWith("api/payments/pending") && request.Method.Method == "GET"
                ? Json(Pending ?? "[]")
                : path.EndsWith("api/discounts/personal") && request.Method.Method == "POST"
                    ? PersonalPost()
                    : new HttpResponseMessage(HttpStatusCode.NotFound);

        return Task.FromResult(response);
    }

    /// <summary>Suite-specific routes hook: return a response or NULL to fall through.</summary>
    protected virtual HttpResponseMessage? RespondCustom(string method, string path, string query, string body) => null;

    private HttpResponseMessage PersonalPost() => PersonalPostStatus is HttpStatusCode.OK
        ? Json("{}")
        : new HttpResponseMessage(PersonalPostStatus)
        {
            Content = new StringContent(
                """{"code":"NotFound","message":"BotUser not found."}""",
                Encoding.UTF8, "application/json")
        };

    protected static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };
}

/// <summary>Capture fake for the admin dispatcher (subclass trick, cf. owner suite).</summary>
public sealed class AdminCaptureBot : TelegramBotClient, IDisposable
{
    public AdminCaptureBot() : base("123:FakeToken", new HttpClient(), CancellationToken.None)
    {
    }

    public List<string> Texts { get; } = [];

    /// <summary>Inline-keyboard messages: text with the FLAT ordered button list.</summary>
    public List<(string Text, List<(string Text, string? Data)> Buttons)> Inline { get; } = [];

    /// <summary>Captured photo uploads: caption + upload file name + stream length.</summary>
    public List<(string? Caption, string? FileName, long StreamLength)> Photos { get; } = [];

    /// <summary>When true, every SendPhoto throws (simulated Telegram failure).</summary>
    public bool FailPhotos { get; set; }

    public void Dispose()
    {
    }

    public override async Task<TResponse> SendRequest<TResponse>(
        Telegram.Bot.Requests.Abstractions.IRequest<TResponse> request,
        CancellationToken cancellationToken = default)
    {
        switch (request)
        {
            case SendMessageRequest send:
                if (!string.IsNullOrEmpty(send.Text))
                {
                    Texts.Add(send.Text);
                }
                if (send.ReplyMarkup is InlineKeyboardMarkup inline)
                {
                    Inline.Add((send.Text ?? string.Empty, inline.InlineKeyboard
                        .SelectMany(r => r)
                        .Select(b => (b.Text, b.CallbackData))
                        .ToList()));
                }
                return (TResponse)(object)new Message();

            case EditMessageTextRequest edit:
                if (!string.IsNullOrEmpty(edit.Text))
                {
                    Texts.Add(edit.Text);
                }
                return (TResponse)(object)new Message();

            case SendPhotoRequest photo:
            {
                if (FailPhotos)
                {
                    throw new InvalidOperationException("simulated Telegram photo failure");
                }
                string? name = null;
                long length = -1;
                if (photo.Photo is InputFileStream file)
                {
                    name = file.FileName;
                    length = file.Content is MemoryStream ms ? ms.Length : -1;
                }
                Photos.Add((photo.Caption, name, length));
                return (TResponse)(object)new Message();
            }

            case AnswerCallbackQueryRequest:
                return (TResponse)(object)true;

            case DeleteMessageRequest:
                return (TResponse)(object)true;

            default:
                throw new NotImplementedException($"Fake for {request.GetType().Name} missing");
        }
    }
}
