using Microsoft.Extensions.Logging;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Platform;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.Admin.UpdateHandlers;

/// <summary>
/// New tenant-facing screens (asked 2026-10-20):
/// - «دریافت لیست اعضا» (G-new): CONFIRMED members of one event, leader first,
///   each member = name line + phone line, delivered in chunks under the
///   Telegram 4096-char message cap;
/// - «💳 اشتراک» card (G4): plan/lifecycle + usage/limit pairs, unlimited when
///   the API limit is null.
/// Both reuse the paged backend APIs already available to admins.
/// </summary>
public sealed partial class AdminDispatcher
{
    /// <summary>Per-message byte budget (chars) below the 4096 hard limit.</summary>
    private const int MembersChunkLimit = 3500;

    // ---- دریافت لیست اعضا (confirmed only) ------------------------------------------

    /// <summary>
    /// Builds ALL confirmed members of the cached event and sends them as chunked
    /// messages. Server rows already arrive ordered: main participant of each
    /// registration first, companions right after (registration order).
    /// </summary>
    private async Task SendEventMembersAsync(long chatId, int idx)
    {
        if (idx < 0 || idx >= conversations.For(chatId).EventCache.Count)
        {
            return;
        }

        var @event = conversations.For(chatId).EventCache[idx];

        // Page through the backend list, keep only Confirmed rows (owner decision:
        // the members list shows who is actually attending).
        var members = await FetchConfirmedMembersAsync(chatId, @event.Id);
        if (members.Count == 0)
        {
            await bot.SendMessage(chatId, S("members_none"));
            return;
        }

        var header = BotStrings.Get("members_title", @event.Name, members.Count);
        var body = FormatMembers(members);

        var message = header + "\n" + body[0];
        for (var i = 1; i < body.Count; i++)
        {
            if (message.Length + body[i].Length + 1 < MembersChunkLimit)
            {
                message += "\n" + body[i];
            }
            else
            {
                await bot.SendMessage(chatId, message);
                message = body[i];
            }
        }

        await bot.SendMessage(chatId, message);
    }

    /// <summary>Fetches every page, filtering to confirmation-status registrations client-side.</summary>
    private async Task<List<EventParticipantDto>> FetchConfirmedMembersAsync(long chatId, Guid eventId)
    {
        var confirmed = new List<EventParticipantDto>();
        const int pageSize = 100;

        for (var page = 1; ; page++)
        {
            var users = await api.GetAsync<PagedResult<EventParticipantDto>>(
                $"api/events/{eventId}/participants?page={page}&pageSize={pageSize}",
                actorTelegramId: chatId, isAdmin: true);

            if (users is null || users.Items.Count == 0)
            {
                break;
            }

            confirmed.AddRange(users.Items.Where(p => p.RegistrationStatus == nameof(Domain.Enums.RegistrationStatus.Confirmed)));

            if (page >= users.TotalPages)
            {
                break;
            }
        }

        return confirmed;
    }

    /// <summary>
    /// Builds the multi-message body blocks: each block is one member's two lines
    /// (name + phone). Leaders get the «(سرگروه)» marker exactly as the owner asked.
    /// </summary>
    private static List<string> FormatMembers(IReadOnlyList<EventParticipantDto> members)
    {
        var blocks = new List<string>(members.Count);
        foreach (var m in members)
        {
            var fullName = $"{m.FirstName} {m.LastName}".Trim();
            var nameLine = m.IsMain
                ? $"{fullName} {BotStrings.Get("members_leader_marker")}"
                : fullName;
            var phone = string.IsNullOrWhiteSpace(m.PhoneNumber)
                ? "-"
                : m.PhoneNumber;

            blocks.Add($"{nameLine}\n{phone}");
        }
        return blocks;
    }

    // ---- G4: 💳 اشتراک -----------------------------------------------------------------

    /// <summary>Single formatted subscription card + back-to-settings button.</summary>
    private async Task ShowSubscriptionAsync(long chatId)
    {
        var sub = await api.GetAsync<TenantSubscriptionDto>(
            "api/limits/subscription", actorTelegramId: chatId, isAdmin: true);

        if (sub is null)
        {
            await bot.SendMessage(chatId, S("sub_load_error"));
            return;
        }

        var unlimited = S("sub_unlimited");
        var maxEvents = sub.MaxEventsThisPeriod?.ToString() ?? unlimited;
        var maxParticipants = sub.MaxParticipantsThisPeriod?.ToString() ?? unlimited;
        var restEvents = sub.MaxEventsThisPeriod is { } me ? (me - sub.EventsHeldThisPeriod).ToString() : unlimited;
        var restParticipants = sub.MaxParticipantsThisPeriod is { } mp
            ? (mp - sub.ParticipantsUsedThisPeriod).ToString()
            : unlimited;

        var dateLine = sub.EndsAt is null
            ? S("sub_no_date")
            : BotStrings.Get("sub_date", FmtDate(sub.EndsAt.Value));

        var gracePart = sub.GraceEndsAt is null
            ? string.Empty
            : "\n" + BotStrings.Get("sub_grace_line", FmtDate(sub.GraceEndsAt.Value));

        var card = BotStrings.Get("sub_title", sub.PlanName ?? "-", StatusText(sub.Status)) + "\n" +
            BotStrings.Get("sub_status_line", StatusText(sub.Status)) + "\n" +
            dateLine + gracePart + "\n" +
            BotStrings.Get("sub_events_period", sub.EventsHeldThisPeriod.ToString("N0"), maxEvents, restEvents) + "\n" +
            BotStrings.Get("sub_participants_period", sub.ParticipantsUsedThisPeriod.ToString("N0"), maxParticipants, restParticipants);

        await bot.SendMessage(chatId, card, replyMarkup: new InlineKeyboardMarkup([
            [InlineKeyboardButton.WithCallbackData(S("back_btn"), "setmenu")]
        ]));
    }

    /// <summary>Persian status label for the subscription card.</summary>
    private static string StatusText(string status) => status switch
    {
        "فعال" => BotStrings.Get("sub_status_active"),
        "لطف" => BotStrings.Get("sub_status_grace"),
        "منقضی" => BotStrings.Get("sub_status_expired"),
        _ => BotStrings.Get("sub_status_none")
    };

    /// <summary>Display date (local, short).</summary>
    private static string FmtDate(DateTimeOffset d) => d.ToLocalTime().ToString("yyyy/MM/dd HH:mm");

    // ---- QR code (creation + event link) ------------------------------------------------

    /// <summary>
    /// Sends ONE message: the QR PNG of the deep link with the FULL link text as
    /// its caption (owner requirement) — the phone gallery shows the whole link
    /// block under the barcode and no second text message is needed.
    /// All failures are non-fatal: if the photo cannot be sent, the same text is
    /// delivered as a plain message so the link is never lost.
    /// </summary>
    private async Task SendLinkWithQrAsync(long chatId, string text, string deepLink)
    {
        try
        {
            var png = QrCode.GeneratePng(deepLink);
            await using var stream = new MemoryStream(png);
            await bot.SendPhoto(
                chatId,
                InputFile.FromStream(stream, "event-qr.png"),
                caption: text);
            return; // success — no separate text message
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "QR send failed for {ChatId} — falling back to plain text", chatId);
        }

        await bot.SendMessage(chatId, text);
    }
}

/// <summary>Thin wrapper over QRCoder so tests can reach the generator easily.</summary>
public static class QrCode
{
    /// <summary>Generates a compact PNG (black modules on white, quiet zone).</summary>
    public static byte[] GeneratePng(string payload, int pixelsPerModule = 8)
    {
        using var generator = new global::QRCoder.QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, global::QRCoder.QRCodeGenerator.ECCLevel.M);
        using var qr = new global::QRCoder.PngByteQRCode(data);
        return qr.GetGraphic(pixelsPerModule);
    }
}
