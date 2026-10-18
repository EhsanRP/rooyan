using System.Net;
using System.Text;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using Xunit;

namespace RooyanEventHandler.Bot.Admin.Tests;

/// <summary>
/// Security contract of the admin bot's API client: same tenant-credential
/// guarantee as the end-user bot, with admin actor headers for reviews.
/// </summary>
public sealed class AdminApiHeaderTests : IDisposable
{
    private const string KnownClientId = "bot_admin_42";
    private const string KnownSecret = "topsecret";

    private HttpRequestMessage? _sent;

    private readonly HttpClient _client;
    private readonly CaptureHandler _handler;

    public AdminApiHeaderTests()
    {
        _handler = new CaptureHandler(request => _sent = request);
        _client = new HttpClient(_handler) { BaseAddress = new Uri("http://localhost:5000/") };
    }

    [Fact]
    public async Task Sends_Tenant_Credentials_And_Admin_Actor()
    {
        var api = new AdminApi(_client, new FixedConfig());
        await api.GetAsync<AdminMeProbe>("api/admin/me", actorTelegramId: 597797446, isAdmin: true);

        Assert.NotNull(_sent);
        Assert.Equal(KnownClientId, Header("X-Client-Id"));
        Assert.Equal(KnownSecret, Header("X-Client-Secret"));
        Assert.Equal("597797446", Header("X-Actor-Telegram-Id"));
        Assert.Equal("BotAdmin", Header("X-Actor-Type"));
    }

    // ---- plumbing -----------------------------------------------------------------

    private string? Header(string name) =>
        _sent!.Headers.TryGetValues(name, out var values) ? values.First() : null;

    private sealed class FixedConfig : IConfigurationHolder
    {
        public string ClientId => KnownClientId;
        public string ClientSecret => KnownSecret;
        public string BotUsername => "test_admin_bot";
    }

    /// <summary>Minimal probe payload shape returned by the stub.</summary>
    public sealed class AdminMeProbe
    {
        public bool IsAdmin { get; set; }
        public string Role { get; set; } = string.Empty;
    }

    private sealed class CaptureHandler(Action<HttpRequestMessage?> capture) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            capture(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"isAdmin\":true,\"role\":\"SuperAdmin\"}",
                    Encoding.UTF8, "application/json")
            });
        }
    }

    public void Dispose() => _client.Dispose();
}

/// <summary>Conversation store lifecycle for admin flows (wizard/review cancellation).</summary>
public sealed class AdminConversationStoreTests
{
    [Fact]
    public void Clear_Resets_Wizard_State()
    {
        var store = new AdminConversationStore();
        var c = store.For(300);

        c.Step = AdminStep.EvtPrice;
        c.DraftName = "Concert";
        c.PayCache.Add(new RooyanEventHandler.Contracts.Admin.PendingPaymentDto(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "E", 1000,
            "payer", 1, DateTimeOffset.UtcNow, 2, 3, "leader", ["c1", "c2"]));

        store.Clear(300);
        var fresh = store.For(300);

        Assert.Equal(AdminStep.None, fresh.Step);
        Assert.Empty(fresh.DraftName);
        Assert.Empty(fresh.PayCache);
    }
}
