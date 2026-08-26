using System.Net;
using System.Text;
using RooyanEventHandler.Bot.ApiClient;
using Xunit;

namespace RooyanEventHandler.Bot.Tests;

/// <summary>
/// Verifies the security contract of the API client (spec §4/§23):
/// tenant credential headers on EVERY request; acting-identity headers only
/// when an actor is supplied, with the admin flag mapped to X-Actor-Type.
/// </summary>
public sealed class BackendApiHeaderTests : IDisposable
{
    private const string KnownClientId = "bot_test_123";
    private const string KnownSecret = "s3cret";

    private HttpRequestMessage? _sent;

    private readonly HttpClient _client;
    private readonly CaptureHandler _handler;

    public BackendApiHeaderTests()
    {
        _handler = new CaptureHandler(request => _sent = request);
        _client = new HttpClient(_handler)
        {
            BaseAddress = new Uri("http://localhost:5000/")
        };
    }

    [Fact]
    public async Task Always_Sends_Tenant_Credentials()
    {
        var api = new BackendApi(_client, new FixedConfig());
        await api.GetAsync<object>("api/events");

        Assert.NotNull(_sent);
        Assert.Equal(KnownClientId, Header("X-Client-Id"));
        Assert.Equal(KnownSecret, Header("X-Client-Secret"));
    }

    [Fact]
    public async Task User_Actor_Headers_Set_Type_BotUser()
    {
        var api = new BackendApi(_client, new FixedConfig());
        await api.GetAsync<object>("api/events", actorTelegramId: 111, isAdmin: false);

        Assert.Equal("111", Header("X-Actor-Telegram-Id"));
        Assert.Equal("BotUser", Header("X-Actor-Type"));
    }

    [Fact]
    public async Task Admin_Actor_Headers_Set_Type_BotAdmin()
    {
        var api = new BackendApi(_client, new FixedConfig());
        await api.GetAsync<object>("api/payments/pending", actorTelegramId: 222, isAdmin: true);

        Assert.Equal("222", Header("X-Actor-Telegram-Id"));
        Assert.Equal("BotAdmin", Header("X-Actor-Type"));
    }

    [Fact]
    public async Task No_Actor_Headers_On_Service_Level_Calls()
    {
        var api = new BackendApi(_client, new FixedConfig());
        await api.GetAsync<object>("api/public/contacts");

        Assert.NotNull(_sent);
        Assert.False(_sent.Headers.Contains("X-Actor-Telegram-Id"));
        Assert.False(_sent.Headers.Contains("X-Actor-Type"));
    }

    // ---- plumbing -----------------------------------------------------------------

    private string? Header(string name) =>
        _sent!.Headers.TryGetValues(name, out var values) ? values.First() : null;

    private sealed class FixedConfig : IConfigurationHolder
    {
        public string ClientId => KnownClientId;
        public string ClientSecret => KnownSecret;
    }

    /// <summary>Intercepts outbound requests, records them, answers with an empty JSON array.</summary>
    private sealed class CaptureHandler(Action<HttpRequestMessage?> capture) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            capture(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json")
            });
        }
    }

    public void Dispose() => _client.Dispose();
}
