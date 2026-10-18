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
            var companionText = p.CompanionNames.Length == 0 ? "ندارد" : string.Join(" ، ", p.CompanionNames);
            var card = S("pay_item", i + 1, p.PayerName, p.EventName,
                Ui.FormatPrice(p.Amount), p.ParticipantCount, p.MainParticipantName, companionText, p.ReceiptFileCount);
            var markup = new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData(S("pay_approve_btn"), $"payok:{i}"),
                 InlineKeyboardButton.WithCallbackData(S("pay_reject_btn"), $"payrej:{i}")]
            ]);

            try
            {
                var fileInfos = await api.GetAsync<List<ReceiptFileInfo>>($"api/payments/{p.PaymentId}/receipts",
                    actorTelegramId: chatId, isAdmin: true) ?? [];

                if (fileInfos.Count == 1)
                {
                    // Use AdminFileId for admin bot
                    var adminFileId = fileInfos[0].AdminFileId;
                    if (!string.IsNullOrEmpty(adminFileId))
                    {
                        await bot.SendPhoto(chatId, adminFileId, caption: card, replyMarkup: markup);
                        continue;
                    }
                }
                if (fileInfos.Count > 1)
                {
                    var media = new List<IAlbumInputMedia>();
                    for (int idx = 0; idx < Math.Min(fileInfos.Count, 10); idx++)
                    {
                        var adminFileId = fileInfos[idx].AdminFileId;
                        if (!string.IsNullOrEmpty(adminFileId))
                        {
                            media.Add(new InputMediaPhoto(adminFileId) { Caption = idx == 0 ? card : null });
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