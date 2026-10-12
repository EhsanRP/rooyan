using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.Admin.UpdateHandlers;

/// <summary>
/// Participant management: search, block, remove, refund.
/// </summary>
public sealed partial class AdminDispatcher
{
    // ---- Participants (§11.3) -------------------------------------------------------------

    private async Task ShowParticipantsAsync(long chatId, AdminConversation c, int eventIdx, int page)
    {
        if (eventIdx < 0 || eventIdx >= c.EventCache.Count)
        {
            return;
        }

        var eventId = c.EventCache[eventIdx].Id;
        c.PartsEventId = eventId;
        c.PartsEventIdx = eventIdx;

        var page_ = await api.GetAsync<PagedResult<EventParticipantDto>>(
            $"api/events/{eventId}/participants?page={page}&pageSize={PageSize}",
            actorTelegramId: chatId, isAdmin: true);

        if (page_ is null || page_.Items.Count == 0)
        {
            await bot.SendMessage(chatId, S("parts_none"));
            return;
        }

        c.PartCache = page_.Items.ToList();

        var rows = c.PartCache
            .Select((p, i) => new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{(p.IsMain ? "★" : "")} {p.FirstName} {p.LastName}", $"partsel:{i}")
            })
            .ToList();

        var nav = new List<InlineKeyboardButton>();
        if (page > 1) nav.Add(InlineKeyboardButton.WithCallbackData("◀️", $"evparts:{eventIdx}:{page - 1}"));
        if (page < page_.TotalPages) nav.Add(InlineKeyboardButton.WithCallbackData("▶️", $"evparts:{eventIdx}:{page + 1}"));
        if (nav.Count > 0) rows.Add(nav.ToArray());
        rows.Add([InlineKeyboardButton.WithCallbackData(S("back_btn"), $"partsback:{eventIdx}")]);

        await bot.SendMessage(chatId, S("parts_title", page, Math.Max(1, page_.TotalPages)),
            replyMarkup: new InlineKeyboardMarkup(rows));
    }

    /// <summary>Action sheet for one selected participant.</summary>
    private async Task ShowParticipantActionsAsync(CallbackQuery callback, int idx)
    {
        var chatId = callback.Message!.Chat.Id;
        var c = conversations.For(chatId);
        if (idx < 0 || idx >= c.PartCache.Count)
        {
            await bot.AnswerCallbackQuery(callback.Id);
            return;
        }

        var p = c.PartCache[idx];
        var deleteRow = new[] { InlineKeyboardButton.WithCallbackData(S("part_delete_btn"), $"partdel:{idx}") };
        var buttons = new List<InlineKeyboardButton[]> { deleteRow };

        if (p.TelegramUserId is not null)
        {
            buttons.Add([InlineKeyboardButton.WithCallbackData(S("part_block_btn"), $"partblock:{idx}")]);
        }

        buttons.Add([InlineKeyboardButton.WithCallbackData(S("part_back"), $"evparts:{c.PartsEventIdx}:1")]);

        await bot.AnswerCallbackQuery(callback.Id);
        await bot.SendMessage(chatId, S("part_info", p.FirstName, p.LastName, p.PhoneNumber, p.RegistrationStatus),
            replyMarkup: new InlineKeyboardMarkup(buttons));
    }

    /// <summary>Removal requires the money-refunded confirmation step (spec §11.3 step 4).</summary>
    private async Task AskRefundConfirmAsync(CallbackQuery callback, int idx)
    {
        var chatId = callback.Message!.Chat.Id;
        var c = conversations.For(chatId);
        if (idx >= c.PartCache.Count)
        {
            return;
        }

        var p = c.PartCache[idx];
        c.RemovalTargetId = p.RegistrationParticipantId;

        await bot.AnswerCallbackQuery(callback.Id);
        await bot.SendMessage(chatId, S("part_delete_confirm", p.FirstName, p.LastName),
            replyMarkup: new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData(S("refund_yes"), "refund:yes"),
                 InlineKeyboardButton.WithCallbackData(S("refund_no"), "refund:no")]
            ]));
    }

    private async Task CompleteRemovalAsync(CallbackQuery callback, bool refunded)
    {
        var chatId = callback.Message!.Chat.Id;
        var c = conversations.For(chatId);
        var rpId = c.RemovalTargetId;

        var participant = c.PartCache.First(p => p.RegistrationParticipantId == rpId);

        await api.PostAsync<object>("api/participants/remove",
            new
            {
                RegistrationId = participant.RegistrationId,
                RegistrationParticipantId = participant.RegistrationParticipantId,
                MoneyRefunded = refunded,
                Note = refunded ? "بازگشت وجه توسط ادمین تأیید شد" : null
            },
            actorTelegramId: chatId, isAdmin: true);

        await bot.AnswerCallbackQuery(callback.Id, S("done_toast"));
        await bot.SendMessage(chatId, S(refunded ? "part_removed_refunded" : "part_removed"));
    }

    private async Task BlockAsync(CallbackQuery callback, int idx, bool block)
    {
        var chatId = callback.Message!.Chat.Id;
        var c = conversations.For(chatId);
        if (idx >= c.PartCache.Count)
        {
            return;
        }

        var targetUserId = c.PartCache[idx].BotUserId;
        if (targetUserId is null)
        {
            await bot.AnswerCallbackQuery(callback.Id, S("block_none"));
            return;
        }

        await api.PostAsync<object>(block ? "api/participants/block" : "api/participants/unblock",
            new { BotUserId = targetUserId, Reason = "Admin action from bot" },
            actorTelegramId: chatId, isAdmin: true);

        await bot.AnswerCallbackQuery(callback.Id, S("done_toast"));
    }
}