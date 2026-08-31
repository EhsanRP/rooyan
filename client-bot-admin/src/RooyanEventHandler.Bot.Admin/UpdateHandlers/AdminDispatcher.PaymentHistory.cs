using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.Admin.UpdateHandlers;

/// <summary>Receipt file info for one payment, in album order.</summary>
public sealed record ReceiptFileInfo(
    string? AdminFileId,
    string? ClientFileId,
    string MimeType,
    long SizeBytes);

/// <summary>
/// Payment history: events → participants → payments with receipts.
/// </summary>
public sealed partial class AdminDispatcher
{
    // ---- Payment history (سوابق پرداخت) -------------------------------------------------

    private async Task ShowPaymentHistoryEventsAsync(long chatId, int page)
    {
        var events = await api.GetAsync<PagedResult<EventSummaryDto>>($"api/events?page={page}&pageSize={PageSize}",
            actorTelegramId: chatId, isAdmin: true);
        if (events is null || events.Items.Count == 0)
        {
            await bot.SendMessage(chatId, S("events_none"));
            return;
        }

        var c = conversations.For(chatId);
        c.HistoryEventCache = events.Items.ToList();

        var rows = c.HistoryEventCache
            .Select((e, i) => new[] { InlineKeyboardButton.WithCallbackData($"{StatusIcon(e.Status)} {e.Name}", $"hist_parts:{i}:1") })
            .ToList();

        var nav = new List<InlineKeyboardButton>();
        if (page > 1) nav.Add(InlineKeyboardButton.WithCallbackData("◀️ قبلی", $"hist_ev:{page - 1}"));
        if (page < events.TotalPages) nav.Add(InlineKeyboardButton.WithCallbackData("بعدی ▶️", $"hist_ev:{page + 1}"));
        if (nav.Count > 0) rows.Add(nav.ToArray());

        await bot.SendMessage(chatId, S("hist_title"),
            replyMarkup: new InlineKeyboardMarkup(rows));
    }

    private async Task ShowPaymentHistoryParticipantsAsync(long chatId, int eventIdx, int page)
    {
        var c = conversations.For(chatId);
        if (eventIdx < 0 || eventIdx >= c.HistoryEventCache.Count) return;
        var eventId = c.HistoryEventCache[eventIdx].Id;
        c.HistoryEventId = eventId;

        var page_ = await api.GetAsync<PagedResult<EventParticipantDto>>(
            $"api/events/{eventId}/participants?page={page}&pageSize={PageSize}",
            actorTelegramId: chatId, isAdmin: true);

        if (page_ is null || page_.Items.Count == 0)
        {
            await bot.SendMessage(chatId, S("parts_none"));
            return;
        }

        c.HistoryPartCache = page_.Items.ToList();

        var rows = c.HistoryPartCache
            .Select((p, i) => new[] { InlineKeyboardButton.WithCallbackData($"{(p.IsMain ? "⭐" : "👤")} {p.FirstName} {p.LastName}", $"hist_pay:{i}:0") })
            .ToList();

        var nav = new List<InlineKeyboardButton>();
        if (page > 1) nav.Add(InlineKeyboardButton.WithCallbackData("◀️ قبلی", $"hist_parts:{eventIdx}:{page - 1}"));
        if (page < page_.TotalPages) nav.Add(InlineKeyboardButton.WithCallbackData("بعدی ▶️", $"hist_parts:{eventIdx}:{page + 1}"));
        if (nav.Count > 0) rows.Add(nav.ToArray());
        rows.Add([InlineKeyboardButton.WithCallbackData(S("hist_back_events"), "hist_ev:1")]);

        await bot.SendMessage(chatId, S("hist_parts_title", c.HistoryEventCache[eventIdx].Name),
            replyMarkup: new InlineKeyboardMarkup(rows));
    }

    private async Task ShowParticipantPaymentsAsync(long chatId, int partIdx, int dummy)
    {
        var c = conversations.For(chatId);
        if (partIdx < 0 || partIdx >= c.HistoryPartCache.Count) return;
        var p = c.HistoryPartCache[partIdx];
        if (p.BotUserId is null) { await bot.SendMessage(chatId, S("hist_no_payments")); return; }

        var payments = await api.GetAsync<List<PaymentHistoryDto>>(
            $"api/payments/history?eventId={c.HistoryEventId}&botUserId={p.BotUserId}",
            actorTelegramId: chatId, isAdmin: true) ?? [];

        if (payments.Count == 0)
        {
            await bot.SendMessage(chatId, S("hist_no_payments"));
            return;
        }

        foreach (var pay in payments)
        {
            var statusText = pay.Status == "Approved" ? S("hist_pay_status_approved")
                : pay.Status == "Rejected" ? S("hist_pay_status_rejected")
                : S("hist_pay_status_pending");
            var card = S("hist_pay_item", p.FirstName + " " + p.LastName, Ui.FormatPrice(pay.Amount), statusText, pay.SubmittedAt?.ToLocalTime().ToString("yyyy/MM/dd HH:mm") ?? "-");

            try
            {
                var fileInfos = await api.GetAsync<List<ReceiptFileInfo>>($"api/payments/{pay.PaymentId}/receipts",
                    actorTelegramId: chatId, isAdmin: true) ?? [];

                if (fileInfos.Count == 1)
                {
                    // Use AdminFileId for admin bot
                    var adminFileId = fileInfos[0].AdminFileId;
                    if (!string.IsNullOrEmpty(adminFileId))
                    {
                        await bot.SendPhoto(chatId, adminFileId, caption: card);
                        continue;
                    }
                }
                if (fileInfos.Count > 1)
                {
                    var media = new List<IAlbumInputMedia>();
                    for (int i = 0; i < Math.Min(fileInfos.Count, 10); i++)
                    {
                        var adminFileId = fileInfos[i].AdminFileId;
                        if (!string.IsNullOrEmpty(adminFileId))
                        {
                            media.Add(new InputMediaPhoto(adminFileId) { Caption = i == 0 ? card : null });
                        }
                    }
                    if (media.Count > 0)
                    {
                        await bot.SendMediaGroup(chatId, media);
                        continue;
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not render history receipts for payment {PaymentId}", pay.PaymentId);
            }

            await bot.SendMessage(chatId, card);
        }

        await bot.SendMessage(chatId, S("hist_back_parts"),
            replyMarkup: new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData(S("hist_back_events"), "hist_ev:1")]
            ]));
    }
}