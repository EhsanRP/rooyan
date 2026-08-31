using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Domain.Enums;
using Microsoft.Extensions.Logging;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.Admin.UpdateHandlers;

/// <summary>
/// Event management: list, create wizard, edit fields, delete, complete, cancel.
/// </summary>
public sealed partial class AdminDispatcher
{
    // ---- Events -------------------------------------------------------------------------

    /// <summary>All events (any status), paginated; creation lives on the TOP keyboard.</summary>
    private async Task ShowEventsAsync(long chatId, int page)
    {
        var events = await api.GetAsync<PagedResult<EventSummaryDto>>($"api/events?page={page}&pageSize={PageSize}",
            actorTelegramId: chatId, isAdmin: true);
        if (events is null || events.Items.Count == 0)
        {
            await bot.SendMessage(chatId, S("events_none"));
            return;
        }

        var c = conversations.For(chatId);
        c.EventCache = events.Items.ToList();

        var rows = c.EventCache
            .Select((e, i) => new[]
            {
                InlineKeyboardButton.WithCallbackData($"{StatusIcon(e.Status)} {e.Name}", $"evm:{i}")
            })
            .ToList();

        var nav = new List<InlineKeyboardButton>();
        if (page > 1) nav.Add(InlineKeyboardButton.WithCallbackData("◀️", $"admev:{page - 1}"));
        if (page < events.TotalPages) nav.Add(InlineKeyboardButton.WithCallbackData("▶️", $"admev:{page + 1}"));
        if (nav.Count > 0) rows.Add(nav.ToArray());

        await bot.SendMessage(chatId, S("events_page", page, Math.Max(1, events.TotalPages)),
            replyMarkup: new InlineKeyboardMarkup(rows));
    }

    private static string StatusIcon(EventStatus s) => s switch
    {
        EventStatus.Active => "🟢",
        EventStatus.Completed => "✅",
        _ => "🔴"
    };

    /// <summary>Manage menu for one cached event.</summary>
    private async Task ShowEventManageAsync(long chatId, int idx)
    {
        var c = conversations.For(chatId);
        if (idx < 0 || idx >= c.EventCache.Count)
        {
            return;
        }

        var e = c.EventCache[idx];

        if (string.IsNullOrWhiteSpace(e.DeepLinkToken))
        {
            await bot.SendMessage(chatId, "❌ DeepLinkToken رویداد خالی است. رویداد را مجدداً باز کنید.");
            return;
        }

        var editRows = new List<InlineKeyboardButton[]>
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData(S("evt_edit_title"), $"evedit_title:{idx}"),
                InlineKeyboardButton.WithCallbackData(S("evt_edit_price"), $"evedit_price:{idx}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(S("evt_edit_capacity"), $"evedit_capacity:{idx}"),
                InlineKeyboardButton.WithCallbackData(S("evt_edit_desc"), $"evedit_desc:{idx}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(S("evt_edit_poster"), $"evedit_poster:{idx}"),
                InlineKeyboardButton.WithCallbackData(S("evt_delete"), $"evdelete:{idx}")
            }
        };

        var rows = new List<InlineKeyboardButton[]>
        {
            new[] { InlineKeyboardButton.WithCallbackData(S("evt_link_btn"), $"evtlink:{idx}") },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(S("evt_manage_participants"), $"evparts:{idx}:1"),
                InlineKeyboardButton.WithCallbackData(S("evt_manage_broadcast"), $"evbcast:{idx}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(S("evt_manage_complete"), $"evcomplete:{idx}"),
                InlineKeyboardButton.WithCallbackData(S("evt_manage_cancel"), $"evcancel:{idx}")
            }
        };

        rows.AddRange(editRows);
        rows.Add([InlineKeyboardButton.WithCallbackData(S("back_btn"), "home")]);

        await bot.SendMessage(chatId,
            $"{StatusIcon(e.Status)} {e.Name}\n🗓 {e.DateText} {e.TimeText}\n👥 {e.OccupiedCount}/{(e.IsUnlimitedCapacity ? "∞" : e.Capacity)}",
            replyMarkup: new InlineKeyboardMarkup(rows));
    }

    /// <summary>Send event deep link to admin.</summary>
    private async Task SendEventLinkAsync(long chatId, int idx)
    {
        var c = conversations.For(chatId);
        if (idx < 0 || idx >= c.EventCache.Count)
        {
            return;
        }

        var e = c.EventCache[idx];
        var botUsername = await api.GetClientBotUsernameAsync();
        if (string.IsNullOrWhiteSpace(botUsername) || string.IsNullOrWhiteSpace(e.DeepLinkToken))
        {
            await bot.SendMessage(chatId, "❌ اطلاعات لینک ناقص است.");
            return;
        }

        var deepLink = $"https://t.me/{botUsername}?start=event_{e.DeepLinkToken}";
        await bot.SendMessage(chatId, $"🔗 لینک رویداد «{e.Name}»:\n{deepLink}");
    }

    // ---- Event edit handlers ------------------------------------------------------

    private async Task StartEditTitleAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.EditStep = 1;
        c.EditTotalSteps = 5;
        var e = c.EventCache[idx];
        await bot.SendMessage(chatId,
            S("edit_step", c.EditStep, c.EditTotalSteps) + "\n" + S("edit_name_prompt"),
            replyMarkup: CancelKeyboard());
        c.Step = AdminStep.EditEvtName;
    }

    private async Task StartEditPriceAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.EditStep = 1;
        c.EditTotalSteps = 5;
        var e = c.EventCache[idx];
        await bot.SendMessage(chatId,
            S("edit_step", c.EditStep, c.EditTotalSteps) + "\n" + S("edit_price_prompt"),
            replyMarkup: CancelKeyboard());
        c.Step = AdminStep.EditEvtPrice;
    }

    private async Task StartEditCapacityAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.EditStep = 1;
        c.EditTotalSteps = 5;
        var e = c.EventCache[idx];
        await bot.SendMessage(chatId,
            S("edit_step", c.EditStep, c.EditTotalSteps) + "\n" + S("edit_capacity_prompt"),
            replyMarkup: CancelKeyboard());
        c.Step = AdminStep.EditEvtCapacity;
    }

    private async Task StartEditDescriptionAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.EditStep = 1;
        c.EditTotalSteps = 5;
        var e = c.EventCache[idx];
        await bot.SendMessage(chatId,
            S("edit_step", c.EditStep, c.EditTotalSteps) + "\n" + S("edit_desc_prompt"),
            replyMarkup: CancelKeyboard());
        c.Step = AdminStep.EditEvtDesc;
    }

    private async Task StartEditPosterAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.EditStep = 1;
        c.EditTotalSteps = 5;
        var e = c.EventCache[idx];
        await bot.SendMessage(chatId,
            S("edit_step", c.EditStep, c.EditTotalSteps) + "\n" + S("edit_poster_prompt"),
            replyMarkup: CancelKeyboard());
        c.Step = AdminStep.EditEvtPoster;
    }

    private async Task ConfirmDeleteEventAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        var e = c.EventCache[idx];
        c.EditingEventIndex = idx;
        await bot.SendMessage(chatId,
            $"⚠️ آیا مطمئن هستید که می‌خواهید رویداد «{e.Name}» را حذف کنید؟\nاین عمل غیرقابل بازگشت است.",
            replyMarkup: new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData(S("confirm_yes"), $"evdelete_yes:{idx}"),
                 InlineKeyboardButton.WithCallbackData(S("confirm_no"), $"evdelete_no:{idx}")]
            ]));
    }

    private async Task DeleteEventAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        var e = c.EventCache[idx];
        await api.PatchAsync<object>($"api/events/{e.Id}", new { Status = "Cancelled" }, actorTelegramId: chatId, isAdmin: true);
        await bot.SendMessage(chatId, $"✅ رویداد «{e.Name}» لغو شد و دیگر نمایش داده نمی‌شود.");
        conversations.Clear(chatId);
        await ShowMainMenuAsync(chatId);
    }

    private async Task UpdateEventFieldAsync(long chatId, AdminConversation c, string field, object value)
    {
        if (c.EditingEventIndex < 0 || c.EditingEventIndex >= c.EventCache.Count) return;
        var e = c.EventCache[c.EditingEventIndex];

        var patch = new Dictionary<string, object> { [field] = value };

        // Special handling for Capacity (null means unlimited)
        if (field == "Capacity" && value is null)
        {
            patch["IsUnlimitedCapacity"] = true;
        }

        try
        {
            await api.PatchAsync<object>($"api/events/{e.Id}", patch, actorTelegramId: chatId, isAdmin: true);
            await bot.SendMessage(chatId, $"✅ فیلد «{field}» بروزرسانی شد.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to update event {EventId} field {Field}", e.Id, field);
            await bot.SendMessage(chatId, $"❌ خطا در بروزرسانی: {ex.Message}");
        }

        c.EditingEventIndex = -1;
        c.Step = AdminStep.None;
        await ShowEventManageAsync(chatId, c.EditingEventIndex);
    }

    /// <summary>Create-event wizard finalization (spec §11.1 steps 2–4).</summary>
    private async Task CreateEventAsync(long chatId, AdminConversation c)
    {
        var result = await api.PostAsync<CreateEventResult>("api/events",
            new
            {
                Name = c.DraftName,
                DescriptionText = c.DraftDesc,
                DescriptionEntitiesJson = c.DraftDescEntitiesJson,
                Capacity = c.DraftCapacity,
                IsUnlimitedCapacity = c.DraftCapacity is null,
                PriceRial = c.DraftPrice,
                DateText = c.DraftDate,
                TimeText = c.DraftTime,
                LocationText = c.DraftLocation,
                PosterAdminFileId = c.DraftPosterAdminFileId,
                PosterClientFileId = c.DraftPosterClientFileId,
                OverCapacityPolicy = 0,
                Guides = c.Guides
            },
            actorTelegramId: chatId, isAdmin: true);

        conversations.Clear(chatId);

        // Non-blocking nudge: without a receiving account users cannot pay (spec §11.2 step 6).
        var methods = await api.GetAsync<List<RooyanEventHandler.Contracts.Payments.PaymentMethodDto>>(
            "api/payments/methods", actorTelegramId: chatId, isAdmin: true) ?? [];

        var clientBotUsername = await api.GetClientBotUsernameAsync();
        var deepLink = string.IsNullOrEmpty(clientBotUsername)
            ? "(لینک در دسترس نیست)"
            : $"https://t.me/{clientBotUsername}?start=event_{result!.DeepLinkToken}";

        await bot.SendMessage(chatId,
            S("evt_created") + "\n" + S("evt_deeplink") +
            $"\n{deepLink}");

        if (methods.Count == 0)
        {
            await bot.SendMessage(chatId, S("evt_no_bank_account"),
                replyMarkup: new InlineKeyboardMarkup([[
                    InlineKeyboardButton.WithCallbackData(S("settings_pay"), "setpay")]]));
        }

        await ShowMainMenuAsync(chatId);
    }

    private async Task CompleteCachedEventAsync(long chatId, AdminConversation c, int idx, bool cancel)
    {
        if (idx < 0 || idx >= c.EventCache.Count)
        {
            return;
        }

        var eventId = c.EventCache[idx].Id;
        await api.PostAsync<object>($"api/events/{eventId}/{(cancel ? "cancel" : "complete")}",
            cancel ? new { Reason = "توسط ادمین لغو شد" } : new { },
            actorTelegramId: chatId, isAdmin: true);
    }

    private async Task FinishEditAsync(long chatId, AdminConversation c)
    {
        await bot.SendMessage(chatId, S("edit_done"));
        c.EditingEventIndex = -1;
        c.EditStep = 0;
        c.Step = AdminStep.None;
        await ShowEventManageAsync(chatId, c.EditingEventIndex);
    }
}