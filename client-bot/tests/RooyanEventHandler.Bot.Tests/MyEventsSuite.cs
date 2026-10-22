using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RooyanEventHandler.Bot;
using RooyanEventHandler.Bot.ApiClient;
using RooyanEventHandler.Bot.State;
using RooyanEventHandler.Bot.UpdateHandlers;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Contracts.Registrations;
using RooyanEventHandler.Domain.Enums;
using Telegram.Bot;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.Tests;

/// <summary>
/// Client-bot suite (Suite C, "رویدادهای من" rework F5): the attended-events
/// list renders as one message with inline buttons, and clicking one shows a
/// NEW message with date + سرگروه + همراه‌ها + «◀️ بازگشت» — no price, no
/// registration buttons.
/// </summary>
public sealed class MyEventsSuite : IDisposable
{
    private const long UserChat = 700;

    private static readonly Guid Event1Id = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Reg1Id = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly ClientFakeApiHandler _handler;
    private readonly HttpClient _http;
    private readonly ClientCaptureBot _bot;

    public MyEventsSuite()
    {
        _handler = new ClientFakeApiHandler();
        _http = new HttpClient(_handler) { BaseAddress = new Uri("http://backend/") };
        _bot = new ClientCaptureBot();
    }

    private UpdateDispatcher Dispatcher() => new(
        _bot,
        new BackendApi(_http, new Holder()),
        new ConversationStore(),
        NullLogger<UpdateDispatcher>.Instance);

    [Fact]
    public async Task Home_Menu_ContainsMyEventsButton()
    {
        // Owner bug report: the handler existed but the home reply-keyboard never
        // showed the «🗓 رویدادهای من» button — users could not reach the menu.
        await Dispatcher().HandleAsync(MessageUpdate("سلام")); // unknown text → home menu

        var home = _bot.Sent.Last(s => s.Reply is not null);
        var rows = home.Reply!.Keyboard.Select(r => r.Select(b => b.Text).ToArray()).ToArray();

        Assert.Contains(rows, r => r.Contains("🗓 رویدادهای من"));
        Assert.Contains(rows, r => r.Contains("📋 رویدادهای فعال"));
    }

    private static Update MessageUpdate(string text) => new()
    {
        Id = Random.Shared.Next(1, int.MaxValue),
        Message = new Message
        {
            Text = text,
            From = new User { Id = UserChat, FirstName = "U" },
            Chat = new Chat { Id = UserChat }
        }
    };

    private static Update Callback(string data) => new()
    {
        Id = Random.Shared.Next(1, int.MaxValue),
        CallbackQuery = new CallbackQuery
        {
            From = new User { Id = UserChat, FirstName = "U" },
            Data = data,
            Message = new Message { Chat = new Chat { Id = UserChat } }
        }
    };

    private void SeedMine()
    {
        _handler.Responses["api/events/mine"] = ListOf(new MyEventDto(
            Event1Id, Reg1Id, "کارگاه فروش", "۱۴۰۴/۰۳/۱۰", "۱۸:۰۰",
            "تهران، سالن همایش", EventStatus.Completed));
    }

    private static string ListOf(params object[] items) => JsonSerializer.Serialize(
        items, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    private static string Json(object item) => JsonSerializer.Serialize(
        item, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    [Fact]
    public async Task MyEvents_List_RendersButtonsOnly()
    {
        SeedMine();

        await Dispatcher().HandleAsync(Callback("myevents"));

        var view = _bot.LastMessageWithButtons;
        Assert.Contains("رویدادهای شما", view.Text);
        var (label, data) = Assert.Single(view.Buttons);
        Assert.Equal("myevt:" + Event1Id, data);
        Assert.DoesNotContain("ریال", view.Text);
    }

    [Fact]
    public async Task MyEventDetail_ShowsDateLeaderCompanions_BackButton()
    {
        SeedMine();
        _handler.Responses[$"api/events/{Event1Id}"] = Json(new EventDetailDto(
            Event1Id, "کارگاه فروش", "توضیح شرکت فروش", null, "۵ اسفند", "۱۸:۰۰",
            "تهران — سالن B", null, null, null, null, 500_000,
            true, null, 6, 6, false, null, 1, EventStatus.Completed,
            "tok_1", []));
        _handler.Responses[$"api/registrations/{Reg1Id}/participants"] = ListOf(
            new RegistrationParticipantDto("Ali", "Karimi", true),
            new RegistrationParticipantDto("Reza", "Moradi", false));

        await Dispatcher().HandleAsync(Callback("myevt:" + Event1Id));

        var view = _bot.LastMessageWithButtons;
        Assert.Contains("کارگاه فروش", view.Text);
        Assert.Contains("۵ اسفند", view.Text);
        Assert.Contains("سرگروه: Ali Karimi", view.Text);
        Assert.Contains("همراه‌ها: Reza Moradi", view.Text);
        // The attendee card never shows money or re-registration entries.
        Assert.DoesNotContain("ریال", view.Text);

        var (_, backData) = Assert.Single(view.Buttons);
        Assert.Equal("myevents", backData);
    }

    [Fact]
    public async Task MyEventDetail_BackendWithoutParticipants_DoesNotCrash()
    {
        SeedMine();
        _handler.Responses[$"api/events/{Event1Id}"] = Json(new EventDetailDto(
            Event1Id, "کارگاه فروش", "توضیح", null, "۵ اسفند", "۱۸:۰۰", "تهران",
            null, null, null, null, 500_000, true, null, 6, 6, false, null, 1,
            EventStatus.Completed, "tok_1", []));
        // participants NOT seeded → the backend answers 404.

        var exception = await Record.ExceptionAsync(() =>
            Dispatcher().HandleAsync(Callback("myevt:" + Event1Id)));

        // The update loop survives a missing row (logged, not crashed).
        Assert.Null(exception);
    }

    public void Dispose()
    {
        _http.Dispose();
        _bot.Dispose();
    }
}

file sealed class Holder : IConfigurationHolder
{
    public string ClientId => "test-client";
    public string ClientSecret => "test-secret";
}

public sealed record ClientView(string Text, IReadOnlyList<(string Label, string? Data)> Buttons);

/// <summary>Synthetic backend for the client-bot my-events flows.</summary>
public sealed class ClientFakeApiHandler : HttpMessageHandler
{
    public Dictionary<string, string> Responses { get; } = [];

    /// <summary>Error envelopes (checked FIRST): the backend's PascalCase Code/Message shape.</summary>
    public Dictionary<string, (HttpStatusCode Status, string Body)> Errors { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.PathAndQuery.Split('?')[0].TrimStart('/');

        if (Errors.TryGetValue(path, out var error))
        {
            return Task.FromResult(new HttpResponseMessage(error.Status)
            {
                Content = new StringContent(error.Body, Encoding.UTF8, "application/json")
            });
        }

        var response = Responses.TryGetValue(path, out var payload)
            ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            }
            : new HttpResponseMessage(HttpStatusCode.NotFound);

        return Task.FromResult(response);
    }
}

/// <summary>Capture fake for UpdateDispatcher (subclass trick).</summary>
public sealed class ClientCaptureBot : TelegramBotClient, IDisposable
{
    public ClientCaptureBot() : base("123:FakeToken", new HttpClient(), CancellationToken.None)
    {
    }

    public List<(string Text, InlineKeyboardMarkup? Inline, ReplyKeyboardMarkup? Reply)> Sent { get; } = [];

    public List<string> Texts => Sent.Select(s => s.Text).ToList();

    /// <summary>The most recent message that carried any keyboard.</summary>
    public ClientView LastMessageWithButtons
    {
        get
        {
            var last = Sent.Last(s => s.Inline is not null || s.Reply is not null);
            var buttons = new List<(string Label, string? Data)>();
            if (last.Inline is { } inline)
            {
                buttons.AddRange(inline.InlineKeyboard.SelectMany(r => r)
                    .Select(b => (b.Text, (string?)b.CallbackData)));
            }

            if (last.Reply is { } reply)
            {
                buttons.AddRange(reply.Keyboard.SelectMany(r => r)
                    .Select(b => (b.Text, (string?)null)));
            }

            return new ClientView(last.Text, buttons);
        }
    }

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
                Sent.Add((send.Text, send.ReplyMarkup as InlineKeyboardMarkup,
                    send.ReplyMarkup switch { ReplyKeyboardMarkup rk => rk, _ => null }));
                return (TResponse)(object)new Message();

            case EditMessageTextRequest edit:
                Sent.Add((edit.Text, edit.ReplyMarkup as InlineKeyboardMarkup, null));
                return (TResponse)(object)new Message();

            case AnswerCallbackQueryRequest:
                return (TResponse)(object)true;

            case DeleteMessageRequest:
                return (TResponse)(object)true;

            default:
                throw new NotImplementedException($"Fake for {request.GetType().Name} missing");
        }
    }
}
