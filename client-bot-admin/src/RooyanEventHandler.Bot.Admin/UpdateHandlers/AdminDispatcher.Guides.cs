using RooyanEventHandler.Bot.Admin.State;
using RooyanEventHandler.Contracts.Events;
using Telegram.Bot;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.Admin.UpdateHandlers;

/// <summary>
/// Event guide management: list, add, edit title/content, delete (cap 10).
/// Single-message UX — the clicked menu message is removed by the router.
/// </summary>
public sealed partial class AdminDispatcher
{
    // ---- Guides -----------------------------------------------------------------

    /// <summary>Single-message guides menu: one button per guide + add at the bottom.</summary>
    private async Task ShowGuidesAsync(long chatId, int eventIdx)
    {
        var c = conversations.For(chatId);
        if (eventIdx < 0 || eventIdx >= c.EventCache.Count)
        {
            return;
        }

        var e = c.EventCache[eventIdx];
        c.GuideEventIdx = eventIdx;
        c.EditingGuideIndex = -1;

        var detail = await api.GetAsync<EventDetailDto>($"api/events/{e.Id}",
            actorTelegramId: chatId, isAdmin: true);
        c.GuideCache = detail?.Guides.ToList() ?? [];

        var capped = c.GuideCache.Count >= 10;
        var text = S(capped ? "guides_title_capped" : "guides_title", e.Name);
        if (c.GuideCache.Count == 0)
        {
            text += "\n" + S("guides_none");
        }

        var rows = c.GuideCache
            .Select((g, i) => new[]
            {
                InlineKeyboardButton.WithCallbackData(g.Title, $"evguide:{i}")
            })
            .ToList();

        if (!capped)
        {
            rows.Add([InlineKeyboardButton.WithCallbackData(S("guide_add_btn"), "evguideadd")]);
        }
        rows.Add([InlineKeyboardButton.WithCallbackData(S("edit_back_btn"), "evguidesback")]);

        await bot.SendMessage(chatId, text, replyMarkup: new InlineKeyboardMarkup(rows));
    }

    /// <summary>Guide detail with edit/delete actions.</summary>
    private async Task ShowGuideDetailAsync(long chatId, int guideIdx)
    {
        var c = conversations.For(chatId);
        if (guideIdx < 0 || guideIdx >= c.GuideCache.Count)
        {
            return;
        }

        c.EditingGuideIndex = guideIdx;
        var g = c.GuideCache[guideIdx];

        var rows = new List<InlineKeyboardButton[]>
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData(S("guide_edit_title_btn"), $"evguidetitle:{guideIdx}"),
                InlineKeyboardButton.WithCallbackData(S("guide_edit_content_btn"), $"evguidecontent:{guideIdx}")
            },
            new[] { InlineKeyboardButton.WithCallbackData(S("guide_delete_btn"), $"evguidedel:{guideIdx}") },
            new[] { InlineKeyboardButton.WithCallbackData(S("guide_back_btn"), "evguidesbacklist") }
        };

        await bot.SendMessage(chatId, S("guide_detail", g.Title, g.ContentText),
            replyMarkup: new InlineKeyboardMarkup(rows));
    }

    private async Task StartGuideAddAsync(long chatId, AdminConversation c)
    {
        if (c.GuideEventIdx < 0 || c.GuideEventIdx >= c.EventCache.Count)
        {
            return;
        }

        c.Step = AdminStep.GuideAddTitle;
        await bot.SendMessage(chatId,
            S("guide_add_title_prompt", c.EventCache[c.GuideEventIdx].Name),
            replyMarkup: CancelKeyboard());
    }

    private async Task StartGuideEditTitleAsync(long chatId, AdminConversation c, int guideIdx)
    {
        if (guideIdx < 0 || guideIdx >= c.GuideCache.Count)
        {
            return;
        }

        c.EditingGuideIndex = guideIdx;
        c.Step = AdminStep.GuideEditTitle;
        await bot.SendMessage(chatId,
            S("guide_edit_title_prompt", c.GuideCache[guideIdx].Title),
            replyMarkup: CancelKeyboard());
    }

    private async Task StartGuideEditContentAsync(long chatId, AdminConversation c, int guideIdx)
    {
        if (guideIdx < 0 || guideIdx >= c.GuideCache.Count)
        {
            return;
        }

        c.EditingGuideIndex = guideIdx;
        c.Step = AdminStep.GuideEditContent;
        await bot.SendMessage(chatId,
            S("guide_edit_content_prompt", c.GuideCache[guideIdx].Title),
            replyMarkup: CancelKeyboard());
    }

    private async Task ConfirmDeleteGuideAsync(long chatId, AdminConversation c, int guideIdx)
    {
        if (guideIdx < 0 || guideIdx >= c.GuideCache.Count)
        {
            return;
        }

        c.EditingGuideIndex = guideIdx;
        var g = c.GuideCache[guideIdx];
        await bot.SendMessage(chatId, S("guide_delete_confirm", g.Title),
            replyMarkup: new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData(S("confirm_yes"), $"evguidedel_yes:{guideIdx}"),
                 InlineKeyboardButton.WithCallbackData(S("confirm_no"), $"evguidedel_no:{guideIdx}")]
            ]));
    }

    /// <summary>Refreshes the cached detail view after a mutation.</summary>
    private async Task RefreshGuidesAsync(long chatId, AdminConversation c)
    {
        if (c.GuideEventIdx < 0 || c.GuideEventIdx >= c.EventCache.Count)
        {
            return;
        }

        var e = c.EventCache[c.GuideEventIdx];
        var detail = await api.GetAsync<EventDetailDto>($"api/events/{e.Id}",
            actorTelegramId: chatId, isAdmin: true);
        c.GuideCache = detail?.Guides.ToList() ?? [];
    }
}
