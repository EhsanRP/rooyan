using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.Admin.UpdateHandlers;

/// <summary>
/// Broadcast flows (§11.4 / §11.5).
/// </summary>
public sealed partial class AdminDispatcher
{
    // ---- Broadcasts (§11.4 / §11.5) -----------------------------------------------------------

    private async Task BeginBroadcastAsync(long chatId, int type, Guid eventId)
    {
        var c = conversations.For(chatId);
        c.BcastType = type;
        c.BcastEventId = eventId;
        c.Step = AdminStep.BcastText;

        await bot.SendMessage(chatId, S("bc_text_prompt"), replyMarkup: CancelKeyboard());
    }

    /// <summary>Preview with recipient count before queueing (spec §11.4 steps 2–4).</summary>
    private async Task PreviewBroadcastAsync(long chatId, AdminConversation c)
    {
        var preview = await api.PostAsync<BroadcastPreviewResult>("api/broadcasts/preview",
            new { Type = c.BcastType, EventId = c.BcastType == 1 ? c.BcastEventId : (Guid?)null, Text = c.BcastText },
            actorTelegramId: chatId, isAdmin: true);

        c.BcastPreviewCount = preview?.RecipientCount ?? 0;

        await bot.SendMessage(chatId, S("bc_preview", c.BcastText, c.BcastPreviewCount),
            replyMarkup: new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData(S("bc_send_btn"), "bcsend"),
                 InlineKeyboardButton.WithCallbackData(S("bc_edit_btn"), "bcedit"),
                 InlineKeyboardButton.WithCallbackData(S("bc_cancel_btn"), "bccancel")]
            ]));
    }

    private async Task QueueBroadcastAsync(long chatId, AdminConversation c)
    {
        await api.PostAsync<object>("api/broadcasts",
            new
            {
                Type = c.BcastType,
                EventId = c.BcastType == 1 ? c.BcastEventId : (Guid?)null,
                Text = c.BcastText
            },
            actorTelegramId: chatId, isAdmin: true);

        conversations.Clear(chatId);
        await bot.SendMessage(chatId, S("bc_queued", c.BcastPreviewCount),
            replyMarkup: new ReplyKeyboardRemove());
        await ShowMainMenuAsync(chatId);
    }
}