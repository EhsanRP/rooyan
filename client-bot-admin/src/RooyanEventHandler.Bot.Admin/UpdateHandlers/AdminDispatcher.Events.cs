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
            },
            // «دریافت لیست اعضا» — exactly above the edit row (owner requirement).
            new[] { InlineKeyboardButton.WithCallbackData(S("evt_members_btn"), $"evmembers:{idx}") },
            new[] { InlineKeyboardButton.WithCallbackData(S("evt_edit_menu"), $"ev_edit_menu:{idx}") },
            new[] { InlineKeyboardButton.WithCallbackData(S("back_btn"), "home") }
        };

        await bot.SendMessage(chatId,
            $"{StatusIcon(e.Status)} {e.Name}\n🗓 {e.DateText} {e.TimeText}\n👥 {e.OccupiedCount}/{(e.IsUnlimitedCapacity ? "∞" : e.Capacity)}",
            replyMarkup: new InlineKeyboardMarkup(rows));
    }

    /// <summary>Shows the edit sub-menu with all edit options.</summary>
    private async Task ShowEditMenuAsync(long chatId, int idx)
    {
        var c = conversations.For(chatId);
        if (idx < 0 || idx >= c.EventCache.Count) return;

        var e = c.EventCache[idx];

        var rows = new List<InlineKeyboardButton[]>
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData(S("edit_option_title"), $"evedit_title:{idx}"),
                InlineKeyboardButton.WithCallbackData(S("edit_option_price"), $"evedit_price:{idx}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(S("edit_option_capacity"), $"evedit_capacity:{idx}"),
                InlineKeyboardButton.WithCallbackData(S("edit_option_desc"), $"evedit_desc:{idx}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(S("edit_option_date"), $"evedit_date:{idx}"),
                InlineKeyboardButton.WithCallbackData(S("edit_option_time"), $"evedit_time:{idx}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(S("edit_option_location"), $"evedit_location:{idx}"),
                InlineKeyboardButton.WithCallbackData(S("edit_option_poster"), $"evedit_poster:{idx}")
            },
            new[] { InlineKeyboardButton.WithCallbackData(S("edit_option_guides"), $"evguides:{idx}") },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(S("edit_option_delete"), $"evdelete:{idx}")
            },
            new[] { InlineKeyboardButton.WithCallbackData(S("edit_back_btn"), $"evm:{idx}") }
        };

        await bot.SendMessage(chatId,
            S("edit_menu_title", e.Name),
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

        // ONE message (owner request): the QR photo carries the whole link text
        // as its caption; photo failures fall back to the same text — the link
        // is always delivered exactly once.
        await SendLinkWithQrAsync(chatId, $"🔗 لینک رویداد «{e.Name}»:\n{deepLink}", deepLink);
    }

    // ---- Event edit handlers ------------------------------------------------------

    private async Task StartEditTitleAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.Step = AdminStep.EditEvtName;
        await bot.SendMessage(chatId, S("edit_name_prompt", c.EventCache[idx].Name), replyMarkup: CancelKeyboard());
    }

    private async Task StartEditPriceAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.Step = AdminStep.EditEvtPrice;
        await bot.SendMessage(chatId, S("edit_price_prompt", c.EventCache[idx].Name), replyMarkup: CancelKeyboard());
    }

    private async Task StartEditCapacityAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.Step = AdminStep.EditEvtCapacity;
        await bot.SendMessage(chatId, S("edit_capacity_prompt", c.EventCache[idx].Name), replyMarkup: CancelKeyboard());
    }

    private async Task StartEditDescriptionAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.Step = AdminStep.EditEvtDesc;
        await bot.SendMessage(chatId, S("edit_desc_prompt", c.EventCache[idx].Name), replyMarkup: CancelKeyboard());
    }

    private async Task StartEditDateAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.Step = AdminStep.EditEvtDate;
        await bot.SendMessage(chatId, S("edit_date_prompt", c.EventCache[idx].Name), replyMarkup: CancelKeyboard());
    }

    private async Task StartEditTimeAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.Step = AdminStep.EditEvtTime;
        await bot.SendMessage(chatId, S("edit_time_prompt", c.EventCache[idx].Name), replyMarkup: CancelKeyboard());
    }

    private async Task StartEditLocationAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.Step = AdminStep.EditEvtLocation;
        await bot.SendMessage(chatId, S("edit_location_prompt", c.EventCache[idx].Name), replyMarkup: CancelKeyboard());
    }

    private async Task StartEditPosterAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.Step = AdminStep.EditEvtPoster;
        await bot.SendMessage(chatId, S("edit_poster_prompt", c.EventCache[idx].Name), replyMarkup: CancelKeyboard());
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
        // Silent soft-delete: DELETE hides the event WITHOUT notifying users.
        // (Cancel lives on a separate menu button and DOES notify participants.)
        await api.DeleteAsync($"api/events/{e.Id}", actorTelegramId: chatId, isAdmin: true);
        await bot.SendMessage(chatId, $"✅ رویداد «{e.Name}» حذف شد و دیگر نمایش داده نمی‌شود.");
        conversations.Clear(chatId);
        await ShowMainMenuAsync(chatId);
    }

    /// <summary>Applies a poster change with ONE patch and ONE menu return.</summary>
    private async Task ApplyPosterEditAsync(long chatId, AdminConversation c)
    {
        if (c.EditingEventIndex < 0 || c.EditingEventIndex >= c.EventCache.Count)
        {
            return;
        }

        var e = c.EventCache[c.EditingEventIndex];
        var patch = new Dictionary<string, object>();
        if (!string.IsNullOrEmpty(c.DraftPosterAdminFileId))
        {
            patch["PosterAdminFileId"] = c.DraftPosterAdminFileId;
        }
        if (!string.IsNullOrEmpty(c.DraftPosterClientFileId))
        {
            patch["PosterClientFileId"] = c.DraftPosterClientFileId;
        }

        c.DraftPosterAdminFileId = null;
        c.DraftPosterClientFileId = null;

        if (patch.Count == 0)
        {
            await ShowEditMenuAsync(chatId, c.EditingEventIndex);
            return;
        }

        try
        {
            await api.PatchAsync<object>($"api/events/{e.Id}", patch, actorTelegramId: chatId, isAdmin: true);
            await bot.SendMessage(chatId, "✅ پوستر به‌روزرسانی شد.");
        }
        catch (AdminApiException apiEx)
        {
            logger.LogWarning(apiEx, "Failed to update event {EventId} poster", e.Id);
            await bot.SendMessage(chatId, ApiErrorText(apiEx));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to update event {EventId} poster", e.Id);
            await bot.SendMessage(chatId, $"❌ خطا در بروزرسانی: {ex.Message}");
        }

        await ShowEditMenuAsync(chatId, c.EditingEventIndex);
    }

    private async Task UpdateEventFieldAsync(long chatId, AdminConversation c, string field, object value)
    {
        if (c.EditingEventIndex < 0 || c.EditingEventIndex >= c.EventCache.Count) return;
        var e = c.EventCache[c.EditingEventIndex];

        var patch = new Dictionary<string, object> { [field] = value };

        // Special handling for Capacity (null means unlimited).
        // The backend only applies capacity when ChangeCapacity=true —
        // without it the PATCH is a silent no-op (the old bug).
        if (field == "Capacity")
        {
            patch["ChangeCapacity"] = true;
            if (value is null)
            {
                patch["IsUnlimitedCapacity"] = true;
            }
        }

        // Map database field names to Persian display names
        var fieldDisplayName = field switch
        {
            "Name" => "نام",
            "DescriptionText" => "توضیحات",
            "Capacity" => "ظرفیت",
            "PriceRial" => "قیمت",
            "DateText" => "تاریخ",
            "TimeText" => "ساعت",
            "LocationText" => "مکان",
            "PosterAdminFileId" => "پوستر",
            "PosterClientFileId" => "پوستر",
            _ => field
        };

        try
        {
            await api.PatchAsync<object>($"api/events/{e.Id}", patch, actorTelegramId: chatId, isAdmin: true);
            await bot.SendMessage(chatId, $"✅ فیلد «{fieldDisplayName}» بروزرسانی شد.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to update event {EventId} field {Field}", e.Id, field);
            var text = ex is AdminApiException apiEx ? ApiErrorText(apiEx) : $"❌ خطا در بروزرسانی: {ex.Message}";
            await bot.SendMessage(chatId, text);
        }

        // Return to edit menu after each field update
        await ShowEditMenuAsync(chatId, c.EditingEventIndex);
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

        if (clientBotUsername.Length > 0)
        {
            // ONE message (owner request): the QR photo takes the whole
            // "created + link" text as its caption; the same text falls back
            // automatically when the photo cannot be sent.
            await SendLinkWithQrAsync(chatId,
                S("evt_created") + "\n" + S("evt_deeplink") + $"\n{deepLink}",
                deepLink);
        }
        else
        {
            await bot.SendMessage(chatId,
                S("evt_created") + "\n" + S("evt_deeplink") + $"\n{deepLink}");
        }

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
        var idx = c.EditingEventIndex;
        c.EditingEventIndex = -1;
        c.EditStep = 0;
        c.Step = AdminStep.None;
        await ShowEventManageAsync(chatId, idx);
    }
}