using Microsoft.Extensions.Logging;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Settings;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.Admin.UpdateHandlers;

/// <summary>
/// SETTINGS panel (spec §13 SettingsController scope: contact / payment /
/// invoice / event-notification / admin-account policies) — partial of AdminDispatcher.
/// All UI text lives in Resources/BotStrings.fa.json.
/// </summary>
public sealed partial class AdminDispatcher
{
    /// <summary>Settings landing menu (inline submenu).</summary>
    private async Task ShowSettingsMenuAsync(long chatId)
    {
        await bot.SendMessage(chatId, S("settings_title"),
            replyMarkup: new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData(S("settings_pay"), "setpay")],
                [InlineKeyboardButton.WithCallbackData(S("settings_contacts"), "setcontact")],
                [InlineKeyboardButton.WithCallbackData(S("settings_channels"), "setchannels")],
                [InlineKeyboardButton.WithCallbackData(S("settings_invoice"), "setinv")],
                [InlineKeyboardButton.WithCallbackData(S("admins_title"), "setadmins")],
                [InlineKeyboardButton.WithCallbackData(S("back_btn"), "home")]
            ]));
    }

    // ---- Payment methods -----------------------------------------------------------

    /// <summary>Lists receiving accounts with default/delete/promote actions.</summary>
    private async Task ShowPayAdminAsync(long chatId)
    {
        var list = await api.GetAsync<List<PaymentMethodAdminDto>>("api/settings/payment-methods",
            actorTelegramId: chatId, isAdmin: true) ?? [];

        var c = conversations.For(chatId);
        c.PayAdminCache = list;

        if (list.Count == 0)
        {
            await bot.SendMessage(chatId, S("pay_none_yet"),
                replyMarkup: AddBack([[
                    InlineKeyboardButton.WithCallbackData(S("add_btn"), "payadd")]]));
            return;
        }

        foreach (var (m, i) in list.Select((m, i) => (m, i)))
        {
            var star = m.IsDefault ? "⭐️ " : "";
            var state = m.IsActive ? "" : $" ({S("admins_inactive")})";
            var row = new List<InlineKeyboardButton>();
            if (!m.IsDefault && m.IsActive)
            {
                row.Add(InlineKeyboardButton.WithCallbackData(S("pay_default_btn"), $"paydef:{i}"));
            }
            row.Add(InlineKeyboardButton.WithCallbackData("🗑", $"paydel:{i}"));

            await bot.SendMessage(chatId,
                $"{star}💳 {m.Title}\n🏦 {m.BankName}\n🔢 {m.CardNumber}{state}",
                replyMarkup: new InlineKeyboardMarkup([row]));
        }

        await bot.SendMessage(chatId, S("add_btn") + ":",
            replyMarkup: AddBack([[
                InlineKeyboardButton.WithCallbackData(S("add_btn"), "payadd")]]));
    }

    /// <summary>Starts the three-step payment-method wizard.</summary>
    private async Task StartPayAddAsync(CallbackQuery callback)
    {
        var chatId = callback.Message!.Chat.Id;
        conversations.For(chatId).Step = AdminStep.PayAddTitle;
        await bot.AnswerCallbackQuery(callback.Id);
        await bot.SendMessage(chatId, S("payadd_title"), replyMarkup: CancelKeyboard());
    }

    private async Task DeletePayAsync(CallbackQuery callback, int idx)
    {
        var chatId = callback.Message!.Chat.Id;
        var c = conversations.For(chatId);
        if (idx >= c.PayAdminCache.Count)
        {
            return;
        }

        await api.DeleteAsync($"api/settings/payment-methods/{c.PayAdminCache[idx].Id}",
            actorTelegramId: chatId, isAdmin: true);
        await bot.AnswerCallbackQuery(callback.Id, S("pay_deleted_toast"));
        await ShowPayAdminAsync(chatId);
    }

    private async Task SetDefaultPayAsync(CallbackQuery callback, int idx)
    {
        var chatId = callback.Message!.Chat.Id;
        var c = conversations.For(chatId);
        if (idx >= c.PayAdminCache.Count)
        {
            return;
        }

        await api.PostAsync<object>($"api/settings/payment-methods/{c.PayAdminCache[idx].Id}/default",
            new { }, actorTelegramId: chatId, isAdmin: true);
        await bot.AnswerCallbackQuery(callback.Id, S("pay_default_toast"));
        await ShowPayAdminAsync(chatId);
    }

    // ---- Contact methods -------------------------------------------------------------

    /// <summary>Lists contact entries with delete buttons and an add entry-point.</summary>
    private async Task ShowContactAdminAsync(long chatId)
    {
        var list = await api.GetAsync<List<ContactMethodAdminDto>>("api/settings/contacts",
            actorTelegramId: chatId, isAdmin: true) ?? [];

        foreach (var (m, i) in list.Select((m, i) => (m, i)))
        {
            var label = string.IsNullOrWhiteSpace(m.DisplayLabel) ? m.Type.ToString() : m.DisplayLabel!;
            await bot.SendMessage(chatId,
                $"{(m.IsActive ? "🟢" : "⚪️")} {label}: {m.Value}",
                replyMarkup: AddBack([[
                    InlineKeyboardButton.WithCallbackData("🗑", $"cdel:{i}")]]));
        }

        await bot.SendMessage(chatId, S("add_btn") + ":",
            replyMarkup: AddBack([
                [InlineKeyboardButton.WithCallbackData("Telegram", "ctype:0"),
                 InlineKeyboardButton.WithCallbackData("Instagram", "ctype:1")],
                [InlineKeyboardButton.WithCallbackData("Phone", "ctype:2"),
                 InlineKeyboardButton.WithCallbackData("WhatsApp", "ctype:3")],
                [InlineKeyboardButton.WithCallbackData("Other", "ctype:6")]
            ]));
    }

    private async Task DeleteContactAsync(CallbackQuery callback, int idx)
    {
        var chatId = callback.Message!.Chat.Id;
        var list = await api.GetAsync<List<ContactMethodAdminDto>>("api/settings/contacts",
            actorTelegramId: chatId, isAdmin: true) ?? [];

        if (idx < list.Count)
        {
            await api.DeleteAsync($"api/settings/contacts/{list[idx].Id}",
                actorTelegramId: chatId, isAdmin: true);
            await bot.AnswerCallbackQuery(callback.Id, S("contact_deleted_toast"));
        }

        await ShowContactAdminAsync(chatId);
    }

    // ---- Channels -----------------------------------------------------------------------

    /// <summary>
    /// Single message: header + one button per channel (tap → delete view) +
    /// add entry-point. Link previews disabled per owner requirement.
    /// </summary>
    private async Task ShowChannelAdminAsync(long chatId)
    {
        var list = await api.GetAsync<List<ChannelAdminDto>>("api/settings/channels",
            actorTelegramId: chatId, isAdmin: true) ?? [];

        conversations.For(chatId).ChannelCache = list;

        var rows = list.Select((ch, i) => new[]
        {
            InlineKeyboardButton.WithCallbackData(ch.Title, $"chview:{i}")
        }).ToList();

        rows.Add([InlineKeyboardButton.WithCallbackData(S("add_btn"), "chadd")]);
        rows.Add([InlineKeyboardButton.WithCallbackData(S("back_btn"), "setmenu")]);

        var sent = await bot.SendMessage(chatId, S("channels_header"),
            replyMarkup: new InlineKeyboardMarkup(rows),
            linkPreviewOptions: new Telegram.Bot.Types.LinkPreviewOptions { IsDisabled = true });
    }

    /// <summary>Delete view for one channel: «🗑 حذف» button.</summary>
    private async Task ShowChannelDeleteViewAsync(CallbackQuery callback, int idx)
    {
        var chatId = callback.Message!.Chat.Id;
        var c = conversations.For(chatId);
        if (idx < 0 || idx >= c.ChannelCache.Count)
        {
            await bot.AnswerCallbackQuery(callback.Id);
            return;
        }

        var ch = c.ChannelCache[idx];
        await bot.AnswerCallbackQuery(callback.Id);
        await bot.SendMessage(chatId,
            $"{ch.Title}\n{ch.TelegramUrl}",
            replyMarkup: new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData(S("channel_delete_btn"), $"chdel:{idx}")],
                [InlineKeyboardButton.WithCallbackData(S("back_btn"), "setchannels")]
            ]));
    }

    private async Task DeleteChannelAsync(CallbackQuery callback, int idx)
    {
        var chatId = callback.Message!.Chat.Id;
        var c = conversations.For(chatId);
        if (idx < 0 || idx >= c.ChannelCache.Count)
        {
            return;
        }

        await api.DeleteAsync($"api/settings/channels/{c.ChannelCache[idx].Id}",
            actorTelegramId: chatId, isAdmin: true);
        await bot.AnswerCallbackQuery(callback.Id, S("pay_deleted_toast"));
        await ShowChannelAdminAsync(chatId);
    }

    // ---- Admin accounts (§3/§5.2) ------------------------------------------------------

    /// <summary>Lists admins with edit/delete actions; add entry-point; SuperAdmin shielded.</summary>
    private async Task ShowAdminsMenuAsync(long chatId)
    {
        var list = await api.GetAsync<List<TenantAdminDto>>("api/settings/admins",
            actorTelegramId: chatId, isAdmin: true) ?? [];

        if (list.Count == 0)
        {
            await bot.SendMessage(chatId, S("admins_none"));
        }

        foreach (var a in list)
        {
            var role = a.Role == Domain.Enums.BotAdminRole.SuperAdmin
                ? S("admins_role_super") : S("admins_role_admin");
            var state = a.IsActive ? S("admins_active") : S("admins_inactive");

            var row = new List<InlineKeyboardButton>();
            if (a.Role != Domain.Enums.BotAdminRole.SuperAdmin)
            {
                row.Add(InlineKeyboardButton.WithCallbackData(
                    a.IsActive ? S("admins_deactivate_btn") : S("admins_activate_btn"),
                    $"adminstoggle:{a.Id}"));
                row.Add(InlineKeyboardButton.WithCallbackData("🗑", $"adminsdel:{a.Id}"));
            }
            row.Add(InlineKeyboardButton.WithCallbackData(S("admins_edit_user_btn"), $"adminsedit:{a.Id}"));

            await bot.SendMessage(chatId,
                $"👤 {a.Username}\n🆔 {a.TelegramUserId}\n{role} — {state}",
                replyMarkup: new InlineKeyboardMarkup([row]));
        }

        await bot.SendMessage(chatId, S("admins_add_btn") + ":",
            replyMarkup: AddBack([[
                InlineKeyboardButton.WithCallbackData(S("admins_add_btn"), "adminsadd")]]));
    }

private async Task ToggleAdminAsync(long chatId, AdminConversation c, Guid id)
    {
        var list = await api.GetAsync<List<TenantAdminDto>>("api/settings/admins",
            actorTelegramId: chatId, isAdmin: true) ?? [];
        var target = list.FirstOrDefault(a => a.Id == id);
        if (target is null)
        {
            await bot.SendMessage(chatId, "❌ ادمین یافت نشد");
            return;
        }

        try
        {
            // Use camelCase for JSON property to match backend expectations
            await api.PatchAsync<object>($"api/settings/admins/{id}",
                new { isActive = !target.IsActive }, actorTelegramId: chatId, isAdmin: true);
            gate.Invalidate(target.TelegramUserId);
            await bot.SendMessage(chatId, S("admins_toggled_toast"));
        }
        catch (AdminApiException ex) when (ex.Status == 409)
        {
            await bot.SendMessage(chatId, S("admins_super_protected"));
        }
        catch (Exception ex)
        {
            await bot.SendMessage(chatId, "❌ خطا در تغییر وضعیت: " + ex.Message);
        }
        await ShowAdminsMenuAsync(chatId);
    }

    private async Task DeleteAdminAsync(long chatId, AdminConversation c, Guid id)
    {
        var list = await api.GetAsync<List<TenantAdminDto>>("api/settings/admins",
            actorTelegramId: chatId, isAdmin: true) ?? [];
        var target = list.FirstOrDefault(a => a.Id == id);
        
        try
        {
            await api.DeleteAsync($"api/settings/admins/{id}", actorTelegramId: chatId, isAdmin: true);
            if (target != null) gate.Invalidate(target.TelegramUserId);
            await bot.SendMessage(chatId, S("admins_deleted_toast"));
        }
        catch (AdminApiException ex) when (ex.Status == 409)
        {
            await bot.SendMessage(chatId, S("admins_super_protected"));
        }
        catch (Exception ex)
        {
            await bot.SendMessage(chatId, "❌ خطا در حذف ادمین: " + ex.Message);
        }
        await ShowAdminsMenuAsync(chatId);
    }

    // ---- Invoice / notification policy (spec §8.2) ------------------------------------------

    /// <summary>Shows current policy values and starts the update wizard.</summary>
    private async Task ShowInvoiceSettingsAsync(long chatId)
    {
        var c = conversations.For(chatId);
        c.SettingsCache = await api.GetAsync<BotSettingsDto>("api/settings", actorTelegramId: chatId, isAdmin: true) ?? new BotSettingsDto();
        var s = c.SettingsCache;

        c.Step = AdminStep.SetValidMin;
        await bot.SendMessage(chatId,
            S("inv_current", s.InvoiceValidInMinutes, s.InvoiceExpirationWarningInMinutes,
                s.EventReminderHours, s.NotifyOnNewEvent ? S("on") : S("off")),
            replyMarkup: CancelKeyboard());
    }

    // ---- Shared helpers ----------------------------------------------------------------------

    /// <summary>Appends a back-to-settings row to any inline layout.</summary>
    private static InlineKeyboardMarkup AddBack(InlineKeyboardButton[][] rows)
    {
        var list = rows.ToList();
        list.Add([InlineKeyboardButton.WithCallbackData(S("back_btn"), "setmenu")]);
        return new InlineKeyboardMarkup(list);
    }
}

