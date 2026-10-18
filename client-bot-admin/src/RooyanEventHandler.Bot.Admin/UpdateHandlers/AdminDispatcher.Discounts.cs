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

    /// <summary>Lists codes with disable/delete buttons for active ones.</summary>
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
                ? $"{d.Value}%" : $"{d.Value:N0} ریال";
            var state = d.IsActive ? "🟢" : "⚪️";

            var row = new List<InlineKeyboardButton>();
            row.Add(InlineKeyboardButton.WithCallbackData(S("disc_detail_btn"), $"ddetail:{i}"));
            if (d.IsActive)
            {
                row.Add(InlineKeyboardButton.WithCallbackData(S("disc_disable_btn"), $"ddisable:{i}"));
            }
            row.Add(InlineKeyboardButton.WithCallbackData(S("disc_delete_btn"), $"ddel:{i}"));

            await bot.SendMessage(chatId,
                $"{state} 🎟 {d.Code} — {type}\n{scope} | مصرف: {d.UsageCount}",
                replyMarkup: new InlineKeyboardMarkup([row.ToArray()]));
        }
    }

    /// <summary>Shows discount detail card.</summary>
    private async Task ShowDiscountDetailAsync(long chatId, int idx)
    {
        var c = conversations.For(chatId);
        if (idx < 0 || idx >= c.DiscountCache.Count)
            return;

        var d = c.DiscountCache[idx];
        var scope = d.ScopeType == DiscountScopeType.Public
            ? S("disc_scope_public") : S("disc_scope_personal");
        var type = d.DiscountType == DiscountValueType.Percentage
            ? $"٪ درصدی ({d.Value}%)" : $"مبلغ ثابت ({d.Value:N0} ریال)";
        var eventText = d.Applicability == Domain.Enums.DiscountApplicabilityType.SpecificEvent
            ? (d.EventName ?? "نامشخص")
            : S("disc_event_all");
        var status = d.IsActive ? S("disc_detail_active") : S("disc_detail_inactive");
        var validFrom = d.ValidFrom.HasValue ? d.ValidFrom.Value.ToLocalTime().ToString("yyyy/MM/dd HH:mm") : "—";
        var expires = d.ExpiresAt.HasValue ? d.ExpiresAt.Value.ToLocalTime().ToString("yyyy/MM/dd HH:mm") : "—";

        var text = $"""
            {status}
            {S("disc_detail_code", d.Code)}
            {S("disc_detail_type", type)}
            {S("disc_detail_scope", scope)}
            {S("disc_detail_event", eventText)}
            {S("disc_detail_valid_from", validFrom)}
            {S("disc_detail_expires", expires)}
            {S("disc_detail_usage", d.UsageCount)}
            {S("disc_detail_saved", d.TotalSavedAmount.ToString("N0"))}
            """;

        await bot.SendMessage(chatId, text);
    }

    /// <summary>Hard-deletes a discount code.</summary>
    private async Task DeleteDiscountAsync(long chatId, int idx)
    {
        var c = conversations.For(chatId);
        if (idx < 0 || idx >= c.DiscountCache.Count)
            return;

        var d = c.DiscountCache[idx];
        await api.DeleteAsync($"api/discounts/{d.Id}", actorTelegramId: chatId, isAdmin: true);
        c.DiscountCache.RemoveAt(idx);
        await bot.SendMessage(chatId, S("disc_deleted"));
        await ShowDiscountListAsync(chatId);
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
            try
            {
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
            catch (AdminApiException ex) when (ex.Status == 404)
            {
                // Owner requirement: explain WHY the target user was not found
                // (no BotUser → the person never started the tenant's client bot).
                conversations.Clear(chatId);
                await bot.SendMessage(chatId, S("disc_target_missing"));
                await ShowMainMenuAsync(chatId);
                return;
            }
        }

        conversations.Clear(chatId);
        await bot.SendMessage(chatId, S("disc_created"));
        await ShowMainMenuAsync(chatId);
    }
}

