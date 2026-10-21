using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RooyanEventHandler.Bot.Admin;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using RooyanEventHandler.Bot.Admin.UpdateHandlers;
using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Contracts.Platform;
using RooyanEventHandler.Domain.Enums;
using Telegram.Bot.Types;

namespace RooyanEventHandler.Bot.Admin.Tests;

/// <summary>
/// Admin-bot behavioral suite (Suite C) — roadmap items asked 2026-10-20:
/// - «📋 دریافت لیست اعضا»: ONLY confirmed registrations, leader first with the
///   «(سرگروه)» marker, every member as name line + phone line (confirmed-only filter
///   is behavioral so stale/mid-flow registrations never leak into the list);
/// - the members button row sits DIRECTLY above the edit row on the manage menu;
/// - «💳 اشتراک» (G4): plan status + usage/limit pairs, null limit = «نامحدود»;
/// - the QR photo (link as caption) on the «دریافت لینک رویداد» flow, with the PNG
///   generator itself unit-checked (header magic + non-empty payload).
/// Template texts are read through BotStrings loaders (same fa.json as production).
/// </summary>
public sealed class AdminMembersAndLimitsTests : IDisposable
{
    private const long AdminChat = 900;
    private static readonly Guid EventId = Guid.NewGuid();
    private const string LinkToken = "tok_abc123";
    private const string ClientBotUsername = "class_client_bot";

    private readonly MembersFakeApiHandler _handler;
    private readonly HttpClient _http;
    private readonly AdminCaptureBot _bot;
    private readonly AdminConversationStore _store = new();

    public AdminMembersAndLimitsTests()
    {
        _handler = new MembersFakeApiHandler();
        _http = new HttpClient(_handler) { BaseAddress = new Uri("http://backend/") };
        _bot = new AdminCaptureBot();
        _store.For(AdminChat).EventCache.Add(new EventSummaryDto(
            EventId, Guid.NewGuid(), "کلاس زبان", "1405/02/10", "18:00", "کلاس ۳",
            PriceRial: 0, EventStatus.Active, IsUnlimitedCapacity: false, Capacity: 30,
            OccupiedCount: 2, IsRegistrationOpen: true, UnavailableReason: null, DeepLinkToken: LinkToken));
    }

    private AdminDispatcher Dispatcher()
    {
        var config = new MemberHolder();
        var api = new AdminApi(_http, config);
        var gate = new AdminGate(api);
        return new AdminDispatcher(_bot, api, _store, gate, NullLogger<AdminDispatcher>.Instance);
    }

    private static Update CallbackUpdate(string data) => new()
    {
        Id = Random.Shared.Next(1, int.MaxValue),
        CallbackQuery = new CallbackQuery
        {
            Id = Guid.NewGuid().ToString("N"),
            From = new User { Id = AdminChat, FirstName = "A" },
            Data = data,
            Message = new Message { Chat = new Chat { Id = AdminChat } }
        }
    };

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

    // ---- دریافت لیست اعضا -----------------------------------------------------------------

    [Fact]
    public async Task MembersList_ConfirmedOnly_LeaderMarked_PhoneOnSecondLine()
    {
        // One confirmed leader, one confirmed companion, one STARTED registration
        // (NOT confirmed → must never appear in the members list).
        _handler.Participants =
        [
            Participant(leader: true, "Ali", "Karimi", "0912 123 4567", RegistrationStatus.Confirmed),
            Participant(leader: false, "Sara", "Nouri", "0935 111 2233", RegistrationStatus.Confirmed),
            Participant(leader: true, "Payam", "Rahimi", "0919 000 0000", RegistrationStatus.Started)
        ];

        await Dispatcher().HandleAsync(CallbackUpdate("evmembers:0"));

        var listing = string.Join("\n----\n", _bot.Texts);
        var header = BotStrings.Get("members_title", "کلاس زبان", 2);
        Assert.Contains(header, listing);

        // Leader: marked, phone directly underneath (the 2-lines-per-member format).
        var leaderBlock = $"Ali Karimi {BotStrings.Get("members_leader_marker")}\n0912 123 4567";
        Assert.Contains(leaderBlock, listing);
        Assert.Contains("Sara Nouri\n0935 111 2233", listing);

        // Confirmed-only: the STARTED registration is filtered out client-side.
        Assert.DoesNotContain("Payam", listing);
    }

    [Fact]
    public async Task MembersList_EmptyEvent_ShowsNoMembersMessage()
    {
        _handler.Participants.Clear();

        await Dispatcher().HandleAsync(CallbackUpdate("evmembers:0"));

        Assert.Contains(_bot.Texts, t => t == BotStrings.Get("members_none"));
        // No stale paging request beyond the first page: one fetch total.
        Assert.Single(_handler.Requests, r => r.Path.Contains("/participants"));
        Assert.Contains("pageSize=100", _handler.Requests.Single(r => r.Path.Contains("/participants")).Query);
    }

    [Fact]
    public async Task ManageMenu_MembersButton_SitsDirectlyAboveEditRow()
    {
        await Dispatcher().HandleAsync(CallbackUpdate("evm:0"));

        var menu = _bot.Inline.Last();
        Assert.Contains("کلاس زبان", menu.Text);
        var membersIdx = menu.Buttons.FindIndex(b => b.Data == "evmembers:0");
        var editIdx = menu.Buttons.FindIndex(b => b.Data == "ev_edit_menu:0");
        Assert.True(membersIdx >= 0, "«دریافت لیست اعضا» button must exist");
        Assert.True(editIdx >= 0, "edit row must exist");
        Assert.Equal(editIdx - 1, membersIdx); // exactly above the edit row
        Assert.Equal("📋 دریافت لیست اعضا", menu.Buttons[membersIdx].Text);
    }

    [Fact]
    public async Task MembersList_LargeList_ChunksUnderCap_AndLosesNoMember()
    {
        // Regression: every member block must survive chunking (the 4096-char cap
        // must only SPLIT messages, never drop members).
        _handler.Participants.Clear();
        for (var i = 0; i < 120; i++)
        {
            _handler.Participants.Add(Participant(leader: i % 10 == 0, "Member", $"{i:D3}",
                $"0912000{i:D5}", RegistrationStatus.Confirmed));
        }

        await Dispatcher().HandleAsync(CallbackUpdate("evmembers:0"));

        // Only member chunks are sent in this flow; none may exceed the budget.
        Assert.All(_bot.Texts, t => Assert.True(t.Length < 3500, $"chunk of {t.Length} chars exceeds the budget"));
        for (var i = 0; i < 120; i++)
        {
            Assert.Contains(_bot.Texts, t => t.Contains($"Member {i:D3}"));
        }
    }

    // ---- G4: 💳 اشتراک ----------------------------------------------------------------------

    [Fact]
    public async Task SubscriptionCard_ShowsStatusDatesUsageAndUnlimited()
    {
        _handler.Subscription = new TenantSubscriptionDto(
            PlanName: "استارت", PlanCode: "START",
            Status: "فعال",
            EndsAt: new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero),
            GraceEndsAt: null,
            EventsHeldThisPeriod: 3, MaxEventsThisPeriod: 5,
            ActiveEvents: 2, MaxActiveEvents: 4,
            TotalEvents: 9, MaxTotalEvents: null,
            ParticipantsUsedThisPeriod: 40, MaxParticipantsThisPeriod: null);

        await Dispatcher().HandleAsync(CallbackUpdate("sub:view"));

        var card = _bot.Texts.Last();
        Assert.Contains(BotStrings.Get("sub_title", "استارت", BotStrings.Get("sub_status_active")), card);
        Assert.Contains(BotStrings.Get("sub_status_line", BotStrings.Get("sub_status_active")), card);
        // Usage/limit pairs: numbers formatted with Persian-agnostic "N0".
        Assert.Contains(BotStrings.Get("sub_events_period",
            (3L).ToString("N0"), "5", "2"), card);
        // Null limit → «نامحدود» both as max and as remaining.
        Assert.Contains(BotStrings.Get("sub_participants_period",
            (40L).ToString("N0"), BotStrings.Get("sub_unlimited"), BotStrings.Get("sub_unlimited")), card);
        // No «تاریخ پایانی ثبت نشده» confusion: EndsAt present → date line shown; no grace line.
        Assert.Contains("پایان اشتراک:", card);
        Assert.DoesNotContain("پایان دوره لطف", card);

        // Back navigation returns to the settings menu.
        Assert.Contains(_bot.Inline.Last().Buttons, b => b.Data == "setmenu");
    }

    // ---- QR: link as caption -----------------------------------------------------------------

    [Fact]
    public async Task EventLink_SingleMessage_QrPhotoWithFullLinkTextAsCaption()
    {
        // Owner request: NO separate text message — the QR photo carries the
        // whole link block ("لینک رویداد «...»" + the deep link) as its caption.
        await Dispatcher().HandleAsync(CallbackUpdate("evtlink:0"));

        var deepLink = $"https://t.me/{ClientBotUsername}?start=event_{LinkToken}";

        var photo = Assert.Single(_bot.Photos);
        Assert.Equal("event-qr.png", photo.FileName);
        Assert.True(photo.StreamLength > 100, "QR PNG stream must be non-trivial");
        Assert.StartsWith("🔗 لینک رویداد", photo.Caption);
        Assert.Contains(deepLink, photo.Caption);

        // the link text arrives ONLY via the photo caption now
        Assert.DoesNotContain(_bot.Texts, t => t.Contains(deepLink));
    }

    [Fact]
    public void QrCode_GeneratePng_ProducesRealPngBytes()
    {
        var png = QrCode.GeneratePng($"https://t.me/{ClientBotUsername}?start=event_{LinkToken}");

        Assert.True(png.Length > 100);
        Assert.Equal(0x89, png[0]);
        Assert.Equal(0x50, png[1]); // 'P'
        Assert.Equal(0x4E, png[2]); // 'N'
        Assert.Equal(0x47, png[3]); // 'G'
    }

    [Fact]
    public void QrPng_PixelsAreExactlyTheQrOfTheBuiltLink()
    {
        // The strongest form of "مطابق لینک ساخته شده": decode the generated
        // image BACK to a module grid and require it to be byte-identical to the
        // QR matrix generated straight from the deep link.
        var deepLink = $"https://t.me/{ClientBotUsername}?start=event_{LinkToken}";
        var png = QrCode.GeneratePng(deepLink);

        using var generator = new QRCoder.QRCodeGenerator();
        using var expectedData = generator.CreateQrCode(deepLink, QRCoder.QRCodeGenerator.ECCLevel.M);
        var expected = expectedData.ModuleMatrix;
        var grid = PngQrGrid.DecodeModules(png, pixelsPerModule: 8);

        Assert.Equal(expected.Count, grid.GetLength(0));
        var mismatches = 0;
        for (var r = 0; r < expected.Count; r++)
        {
            for (var c = 0; c < expected.Count; c++)
            {
                if (expected[r][c] != grid[r, c]) mismatches++;
            }
        }

        Assert.True(mismatches == 0,
            $"{mismatches} modules differ — the PNG is not the QR of \"{deepLink}\"");
    }

    [Fact]
    public async Task CreateWizard_QrPhoto_CaptionMatchesLinkBuiltFromApiToken()
    {
        // Full 9-step wizard: the link is built from the token the API RETURNS,
        // and the QR caption must be exactly that link (owner requirement).
        _handler.CreatedEventToken = "tok_created_9";

        var d = Dispatcher();
        await d.HandleAsync(CallbackUpdate("newevent"));          // wizard step 1 prompt
        await d.HandleAsync(MessageUpdate("کارگاه تابستانه"));    // name
        await d.HandleAsync(MessageUpdate("شرح رویداد"));         // description
        await d.HandleAsync(MessageUpdate("50"));                 // capacity
        await d.HandleAsync(MessageUpdate("120000"));             // price (rial)
        await d.HandleAsync(MessageUpdate("1405/06/01"));         // date
        await d.HandleAsync(MessageUpdate("10:00"));              // time
        await d.HandleAsync(MessageUpdate("سالن اجتماعات"));      // location
        await d.HandleAsync(MessageUpdate("رد"));                 // skip poster
        await d.HandleAsync(MessageUpdate("0"));                  // 0 guides → create

        // The POST actually carried the wizard draft (Persian arrives \u-escaped — parse it).
        var post = _handler.Requests.Single(r => r.Method == "POST" && r.Path == "api/events");
        using (var body = System.Text.Json.JsonDocument.Parse(post.Body))
        {
            var name = body.RootElement.EnumerateObject()
                .First(p => p.Name.Equals("name", StringComparison.OrdinalIgnoreCase)).Value.GetString();
            Assert.Equal("کارگاه تابستانه", name);
        }
        Assert.Contains("120000", post.Body);

        // ONE message: the full "created + link" text rides on the QR caption,
        // and the link is built from the token the API RETURNED.
        var deepLink = $"https://t.me/{ClientBotUsername}?start=event_{_handler.CreatedEventToken}";
        var photo = Assert.Single(_bot.Photos);
        Assert.StartsWith("✅ رویداد ساخته شد!", photo.Caption);
        Assert.Contains(deepLink, photo.Caption);
        Assert.True(photo.StreamLength > 100, "QR PNG must be non-empty");

        // no separate text message repeats the link anymore
        Assert.DoesNotContain(_bot.Texts, t => t.Contains(deepLink));
    }

    [Fact]
    public async Task QrFailure_FallsBackToPlainLinkText()
    {
        // Owner requirement: if the photo cannot be sent, the same link text is
        // delivered as a plain message — the link is never lost, exactly once.
        _bot.FailPhotos = true;

        var d = Dispatcher();
        await d.HandleAsync(CallbackUpdate("evtlink:0"));

        Assert.Contains(_bot.Texts, t => t.Contains(
            $"https://t.me/{ClientBotUsername}?start=event_{LinkToken}"));
        Assert.Empty(_bot.Photos);
    }

    // ---- helpers -----------------------------------------------------------------------------

    private static object Participant(bool leader, string first, string last, string phone,
        RegistrationStatus status) => new
    {
        registrationParticipantId = Guid.NewGuid(),
        registrationId = Guid.NewGuid(),
        personId = Guid.NewGuid(),
        botUserId = (Guid?)Guid.NewGuid(),
        telegramUserId = (long?)Random.Shared.Next(1000, 9999),
        firstName = first,
        lastName = last,
        phoneNumber = phone,
        isMain = leader,
        registrationStatus = status.ToString()
    };

    public void Dispose()
    {
        _http.Dispose();
        _bot.Dispose();
    }
}

/// <summary>Holder stub for AdminApi's credential config (Suite C).</summary>
internal sealed class MemberHolder : IConfigurationHolder
{
    public string ClientId => "test-client";
    public string ClientSecret => "test-secret";
    public string BotUsername => "test_admin_bot";
}

/// <summary>Fake backend serving the participants list, subscription card, and client-bot name.</summary>
internal sealed class MembersFakeApiHandler : AdminFakeApiHandler
{
    private static readonly JsonSerializerOptions Camel = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Raw participant rows for the (single) event.</summary>
    public List<object> Participants { get; set; } =
    [
        new
        {
            registrationParticipantId = Guid.NewGuid(),
            registrationId = Guid.NewGuid(),
            personId = Guid.NewGuid(),
            botUserId = (Guid?)Guid.NewGuid(),
            telegramUserId = (long?)1234L,
            firstName = "Seed",
            lastName = "Row",
            phoneNumber = "-",
            isMain = true,
            registrationStatus = "Confirmed"
        }
    ];

    public TenantSubscriptionDto? Subscription { get; set; }

    /// <summary>Deep-link token the fake backend "creates" for POST api/events.</summary>
    public string CreatedEventToken { get; set; } = "tok_created_1";

    public Guid CreatedEventId { get; set; } = Guid.NewGuid();

    protected override HttpResponseMessage? RespondCustom(string method, string path, string query, string body)
    {
        // ---- create-event wizard endpoints ----
        if (method == "GET" && path.EndsWith("api/bots/me/write-status"))
        {
            return Json("""{"blockCode":null}""");
        }

        if (method == "GET" && path.EndsWith("api/payments/methods"))
        {
            return Json("[]");
        }

        if (method == "POST" && path.EndsWith("api/events"))
        {
            return Json(JsonSerializer.Serialize(
                new { eventId = CreatedEventId, deepLinkToken = CreatedEventToken }, Camel));
        }

        if (method == "GET" && path.Contains("/participants"))
        {
            var page = 1;
            var pageSize = 100;
            foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=');
                if (kv.Length == 2 && kv[0] == "page") page = int.Parse(kv[1]);
                if (kv.Length == 2 && kv[0] == "pageSize") pageSize = int.Parse(kv[1]);
            }

            var result = new PagedResult<EventParticipantDto>(
                JsonSerializer.Deserialize<List<EventParticipantDto>>(
                    JsonSerializer.Serialize(Participants, Camel), Camel)!.AsReadOnly(),
                page, pageSize, Participants.Count);
            return Json(JsonSerializer.Serialize(result, Camel));
        }

        if (method == "GET" && path.EndsWith("api/limits/subscription") && Subscription is not null)
        {
            return Json(JsonSerializer.Serialize(Subscription, Camel));
        }

        if (method == "GET" && path.EndsWith("api/bots/me/client-bot"))
        {
            return Json(JsonSerializer.Serialize(new ClientBotDto("class_client_bot"), Camel));
        }

        return null;
    }
}
