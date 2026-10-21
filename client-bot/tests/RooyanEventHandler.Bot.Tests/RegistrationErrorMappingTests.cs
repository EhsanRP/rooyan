using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using RooyanEventHandler.Bot;
using RooyanEventHandler.Bot.ApiClient;
using RooyanEventHandler.Bot.Resources;
using RooyanEventHandler.Bot.State;
using RooyanEventHandler.Bot.UpdateHandlers;
using Telegram.Bot.Types;

namespace RooyanEventHandler.Bot.Tests;

/// <summary>
/// G2 user-facing mapping (roadmap 2026-10-19): the backend envelope code
/// «RegistrationPostExpiryBlocked» must surface as the dedicated Persian text
/// «⛔️ ثبت‌نام پس از انقضای اشتراک مجموعه بسته شده است.» — NOT the generic
/// failure text. Drives the REAL multi-step registration flow (name → last name
/// → phone → companions = 0) against an error-enveloping fake backend, and locks
/// the sibling mappings (plan cap / service expired / unknown fallback) as well.
/// Expected strings are read from the BotStrings loader (same fa.json as runtime).
/// </summary>
public sealed class RegistrationErrorMappingTests : IDisposable
{
    private const long UserChat = 800;
    private static readonly Guid EventId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private readonly ClientFakeApiHandler _handler;
    private readonly HttpClient _http;
    private readonly ClientCaptureBot _bot;

    public RegistrationErrorMappingTests()
    {
        _handler = new ClientFakeApiHandler();
        _http = new HttpClient(_handler) { BaseAddress = new Uri("http://backend/") };
        _bot = new ClientCaptureBot();
    }

    private UpdateDispatcher Dispatcher() => new(
        _bot,
        new BackendApi(_http, new MyHolder()),
        new ConversationStore(),
        NullLogger<UpdateDispatcher>.Instance);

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

    private static Update Message(string text) => new()
    {
        Id = Random.Shared.Next(1, int.MaxValue),
        Message = new Message
        {
            Text = text,
            From = new User { Id = UserChat, FirstName = "U" },
            Chat = new Chat { Id = UserChat }
        }
    };

    [Theory]
    [InlineData("RegistrationPostExpiryBlocked", "err_reg_after_expiry")]
    [InlineData("PlanLimitExceeded", "err_plan_limit")]
    [InlineData("SubscriptionExpired", "err_service_expired")]
    [InlineData("BotDeactivated", "err_service_expired")]
    [InlineData("SomethingBrandNew", "reg_failed")]
    public async Task BackendErrorEnvelope_MapsToDedicatedPersianText(string code, string expectedKey)
    {
        // Backend middleware shape: PascalCase Code/Message (ErrorEnvelopeMiddleware).
        _handler.Errors["api/registrations"] = (HttpStatusCode.UnprocessableEntity,
            $"{{\"Code\":\"{code}\",\"Message\":\"blocked by policy\",\"Detail\":null}}");

        var d = Dispatcher();
        await d.HandleAsync(Callback($"register:{EventId}")); // step 1: ask first name
        await d.HandleAsync(Message("Ali"));                  // first name
        await d.HandleAsync(Message("Karimi"));               // last name
        await d.HandleAsync(Message("09123456789"));          // phone
        await d.HandleAsync(Message("0"));                    // 0 companions → POST api/registrations

        var expected = BotStrings.Get(expectedKey);
        Assert.Equal(expected, _bot.Texts.Last());
        Assert.DoesNotContain(_bot.Texts, t => t == BotStrings.Get("reg_failed") && t != expected);
    }

    [Fact]
    public async Task PostExpiryBlock_UsesTheDedicatedG2Text_NotTheGenericFailure()
    {
        _handler.Errors["api/registrations"] = (HttpStatusCode.Conflict,
            """{"Code":"RegistrationPostExpiryBlocked","Message":"after full expiry"}""");

        var d = Dispatcher();
        await d.HandleAsync(Callback($"register:{EventId}"));
        await d.HandleAsync(Message("Sara"));
        await d.HandleAsync(Message("Nouri"));
        await d.HandleAsync(Message("09351112233"));
        await d.HandleAsync(Message("0"));

        var text = _bot.Texts.Last();
        Assert.Equal("⛔️ ثبت‌نام پس از انقضای اشتراک مجموعه بسته شده است.", text);
        Assert.Equal(BotStrings.Get("err_reg_after_expiry"), text);
    }

    public void Dispose()
    {
        _http.Dispose();
        _bot.Dispose();
    }
}

/// <summary>Holder stub for the client BackendApi credential config.</summary>
file sealed class MyHolder : IConfigurationHolder
{
    public string ClientId => "test-client";
    public string ClientSecret => "test-secret";
}
