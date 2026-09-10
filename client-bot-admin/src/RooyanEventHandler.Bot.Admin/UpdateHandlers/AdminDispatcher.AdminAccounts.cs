using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.Admin.UpdateHandlers;

/// <summary>
/// Admin accounts management: add, edit, toggle, delete.
/// </summary>
public sealed partial class AdminDispatcher
{
    // ---- Admin accounts (spec §3/§5.2) ------------------------------------------------------

    private async Task ShowAdminsMenuAsync(long chatId)
    {
        var admins = await api.GetAsync<List<TenantAdminDto>>("api/settings/admins",
            actorTelegramId: chatId, isAdmin: true) ?? [];

        if (admins.Count == 0)
        {
            await bot.SendMessage(chatId, S("admins_none"),
                replyMarkup: new InlineKeyboardMarkup([[
                    InlineKeyboardButton.WithCallbackData(S("admins_add_btn"), "adminsadd")]]));
            return;
        }

        foreach (var a in admins)
        {
            var role = a.Role == BotAdminRole.SuperAdmin ? S("admins_role_super") : S("admins_role_admin");
            var state = a.IsActive ? S("admins_active") : S("admins_inactive");
            var row = new List<InlineKeyboardButton>();

            if (a.Role != BotAdminRole.SuperAdmin)
            {
                row.Add(InlineKeyboardButton.WithCallbackData(state == S("admins_active")
                    ? S("admins_deactivate_btn") : S("admins_activate_btn"), $"adminstoggle:{a.Id}:{(a.IsActive ? 0 : 1)}"));
                row.Add(InlineKeyboardButton.WithCallbackData(S("admins_edit_user_btn"), $"adminsedit:{a.Id}"));
                row.Add(InlineKeyboardButton.WithCallbackData(S("admins_delete_btn"), $"adminsdel:{a.Id}"));
            }
            else
            {
                row.Add(InlineKeyboardButton.WithCallbackData(S("admins_super_protected"), "noop"));
            }

            await bot.SendMessage(chatId,
                $"{role} {state}\n🆔 {a.TelegramUserId} | @{a.Username}",
                replyMarkup: new InlineKeyboardMarkup([row]));
        }

        await bot.SendMessage(chatId, S("admins_add_btn") + ":",
            replyMarkup: new InlineKeyboardMarkup([[
                InlineKeyboardButton.WithCallbackData(S("admins_add_btn"), "adminsadd")]]));
    }

    private async Task DeleteAdminAsync(long chatId, AdminConversation c, Guid adminId)
    {
        await api.DeleteAsync($"api/settings/admins/{adminId}",
            actorTelegramId: chatId, isAdmin: true);
        await bot.SendMessage(chatId, S("admins_deleted_toast"));
        await ShowAdminsMenuAsync(chatId);
    }

    private async Task ToggleAdminAsync(long chatId, AdminConversation c, Guid adminId, bool makeActive)
    {
        // The backend has no /toggle route — flip IsActive via the update endpoint.
        await api.PatchAsync<object>($"api/settings/admins/{adminId}",
            new { IsActive = makeActive }, actorTelegramId: chatId, isAdmin: true);
        await bot.SendMessage(chatId, S("admins_toggled_toast"));
        await ShowAdminsMenuAsync(chatId);
    }
}