using RooyanEventHandler.Contracts.Admin;
using Microsoft.Extensions.Logging;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Domain.Enums;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.Admin.UpdateHandlers;

/// <summary>
/// DISCOUNT CODES panel (spec §8.3/§13): global (public) and personal
/// (single-user) codes — create, list, disable. Personal targets resolve by
/// Telegram id OR @username (owner requirement).
/// </summary>
public sealed partial class AdminDispatcher
{
    /// <summary>Discounts landing menu.</summary>
    private async Task ShowDiscountsMenuAsync(long chatId)
    {
        await bot.SendMessage(chatId, S("disc_title"),
            replyMarkup: new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData(S("disc_add_public"), "dpub")],
                [InlineKeyboardButton.WithCallbackData(S("disc_add_personal"), "dper")],
                [InlineKeyboardButton.WithCallbackData(S("disc_list"), "dlist")],
                [InlineKeyboardButton.WithCallbackData(S("back_btn"), "home")]
            ]));
    }

    /// <summary>Starts code creation for the chosen scope.</summary>
    private async Task StartDiscountAsync(CallbackQuery callback, int scope)
    {
        var chatId = callback.Message!.Chat.Id;
        var c = conversations.For(chatId);
        c.DiscScope = scope;
        c.Step = AdminStep.DiscCode;
        await bot.AnswerCallbackQuery(callback.Id);
        await bot.SendMessage(chatId, S("disc_code_prompt"), replyMarkup: CancelKeyboard());
    }

    /// <summary>Lists codes with disable buttons for active ones.</summary>
    private async Task ShowDiscountListAsync(long chatId)
    {
        var list = await api.GetAsync<List<DiscountDto>>("api/discounts",
            actorTelegramId: chatId, isAdmin: true) ?? [];

        conversations.For(chatId).DiscountCache = list;

        if (list.Count == 0)
        {
            await bot.SendMessage(chatId, S("disc_none"));
            return;
        }

        foreach (var (d, i) in list.Select((d, i) => (d, i)))
        {
            var scope = d.ScopeType == DiscountScopeType.Public
                ? S("disc_scope_public") : S("disc_scope_personal");
            var type = d.DiscountType == DiscountValueType.Percentage
                ? $"{d.Value}%" : S("disc_type_fixed");
            var state = d.IsActive ? "🟢" : "⚪️";

            var row = new List<InlineKeyboardButton>();
            if (d.IsActive)
            {
                row.Add(InlineKeyboardButton.WithCallbackData(S("disc_disable_btn"), $"ddisable:{i}"));
            }

            await bot.SendMessage(chatId,
                $"{state} 🎟 {d.Code} — {type}\n{scope}",
                replyMarkup: new InlineKeyboardMarkup([row]));
        }
    }

    /// <summary>Creates the code via the API after all prompts complete.</summary>
    private async Task CreateDiscountAsync(long chatId, AdminConversation c)
    {
        if (c.DiscScope == 0)
        {
            await api.PostAsync<object>("api/discounts",
                new
                {
                    Code = c.DiscCode,
                    ScopeType = 0,
                    Applicability = 0,
                    DiscountType = c.DiscIsPercent ? 0 : 1,
                    Value = c.DiscValue
                },
                actorTelegramId: chatId, isAdmin: true);
        }
        else
        {
            var byTelegram = long.TryParse(c.DiscTarget, out var tgId);
            await api.PostAsync<object>("api/discounts/personal",
                new
                {
                    TelegramUserId = byTelegram ? tgId : (long?)null,
                    Username = byTelegram ? null : c.DiscTarget,
                    Code = c.DiscCode,
                    DiscountType = c.DiscIsPercent ? 0 : 1,
                    Value = c.DiscValue
                },
                actorTelegramId: chatId, isAdmin: true);
        }

        conversations.Clear(chatId);
        await bot.SendMessage(chatId, S("disc_created"));
        await ShowMainMenuAsync(chatId);
    }
}

