using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Payments;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.Admin.UpdateHandlers;

/// <summary>
/// Payment review: pending list, approve/reject, receipts.
/// </summary>
public sealed partial class AdminDispatcher
{
    // ---- Payments review -------------------------------------------------------------------

    private async Task ShowPendingPaymentsAsync(long chatId)
    {
        var pending = await api.GetAsync<List<PendingPaymentDto>>("api/payments/pending",
            actorTelegramId: chatId, isAdmin: true) ?? [];

        var c = conversations.For(chatId);
        c.PayCache = pending;

        if (pending.Count == 0)
        {
            await bot.SendMessage(chatId, S("pay_none"));
            return;
        }

        foreach (var (p, i) in pending.Select((p, i) => (p, i)))
        {
            var card = S("pay_item", i + 1, p.PayerName, p.EventName,
                Ui.FormatPrice(p.Amount), p.ReceiptFileCount);
            var markup = new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData(S("pay_approve_btn"), $"payok:{i}"),
                 InlineKeyboardButton.WithCallbackData(S("pay_reject_btn"), $"payrej:{i}")]
            ]);

            try
            {
                var files = await api.GetAsync<List<string>>($"api/payments/{p.PaymentId}/receipts",
                    actorTelegramId: chatId, isAdmin: true) ?? [];

                if (files.Count == 1)
                {
                    // Single photo + review card merged as its caption.
                    await bot.SendPhoto(chatId, files[0], caption: card, replyMarkup: markup);
                    continue;
                }

                if (files.Count > 1)
                {
                    // Telegram API limitation: albums cannot carry buttons —
                    // album first, card immediately after.
                    await bot.SendMediaGroup(chatId,
                        files.Take(10).Select(f => (Telegram.Bot.Types.IAlbumInputMedia)new Telegram.Bot.Types.InputMediaPhoto(f)));
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not render receipts for payment {PaymentId}", p.PaymentId);
            }

            await bot.SendMessage(chatId, card, replyMarkup: markup);
        }
    }

    private async Task ApproveCachedPaymentAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.PayCache.Count)
        {
            return;
        }

        await api.PostAsync<object>($"api/payments/{c.PayCache[idx].PaymentId}/approve",
            new { }, actorTelegramId: chatId, isAdmin: true);
    }
}