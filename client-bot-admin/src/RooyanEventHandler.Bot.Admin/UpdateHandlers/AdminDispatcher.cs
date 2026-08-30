using Microsoft.Extensions.Logging;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Domain.Enums;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.Admin.UpdateHandlers;

public sealed record PaymentHistoryDto(Guid PaymentId, Guid RegistrationId, long Amount, string Status, DateTimeOffset? SubmittedAt, DateTimeOffset? ReviewedAt, string EventName, string PayerName, int ReceiptFileCount);


/// <summary>
/// Admin-panel update handler (spec §11.1, §11.3–§11.5, §9.2/§12 reviews, §13 settings
/// incl. admin-account management).
///
/// SECURITY (owner requirement): every new chat is verified through
/// GET /api/admin/me before ANY menu is shown. Non-admins receive a single
/// refusal notice and are then ignored entirely.
/// </summary>
public sealed partial class AdminDispatcher(
    ITelegramBotClient bot,
    AdminApi api,
    AdminConversationStore conversations,
    AdminGate gate,
    ILogger<AdminDispatcher> logger)
{
    private const int PageSize = 6;
    private readonly Dictionary<long, bool> _refused = [];

    /// <summary>String lookup shortcut — all UI text lives in Resources/BotStrings.fa.json.</summary>
    private static string S(string key, params object[] args) => BotStrings.Get(key, args);

    /// <summary>Cancel keyboard shown during every multi-step flow (spec §10).</summary>
    private static ReplyKeyboardMarkup CancelKeyboard() =>
        new([["لغو ❌"]]) { ResizeKeyboard = true };

    /// <summary>Entry point for every raw Telegram update.</summary>
    /// <param name="update">Raw update from polling or webhook.</param>
    public async Task HandleAsync(Update update)
    {
        var chatId = update.Message?.Chat.Id ?? update.CallbackQuery?.Message?.Chat.Id;
        if (chatId is null)
        {
            return;
        }

        var actorId = update.Message?.From?.Id ?? update.CallbackQuery!.From.Id;

        try
        {
            if (!await gate.IsAdminAsync(actorId))
            {
                if (!_refused.TryGetValue(chatId.Value, out _))
                {
                    _refused[chatId.Value] = true;
                    await bot.SendMessage(chatId.Value, S("not_admin"));
                }
                return;
            }

            switch (update)
            {
                case { Message: { } message }:
                    await HandleMessageAsync(message);
                    break;
                case { CallbackQuery: { } callback }:
                    await HandleCallbackAsync(callback);
                    break;
            }
        }
        catch (AdminApiException ex)
        {
            logger.LogWarning(ex, "Backend rejected an admin update");
            await bot.SendMessage(chatId.Value, S("api_error"));
        }
    }

    // ---- Messages ---------------------------------------------------------------------

    private async Task HandleMessageAsync(Message message)
    {
        var chatId = message.Chat.Id;
        var text = message.Text ?? string.Empty;
        var c = conversations.For(chatId);

        if (text is "/start" or "/menu")
        {
            conversations.Clear(chatId);
            await ShowMainMenuAsync(chatId);
            return;
        }

        if (text is "/cancel" or "لغو ❌")
        {
            conversations.Clear(chatId);
            await bot.SendMessage(chatId, S("cancelled"), replyMarkup: new ReplyKeyboardRemove());
            await ShowMainMenuAsync(chatId);
            return;
        }

        if (c.Step == AdminStep.EvtPoster && message.Photo is { Length: > 0 })
        {
            var photo = message.Photo.OrderBy(p => p.FileSize).Last();
            c.DraftPosterFileId = photo.FileId;

            // Download the file from Telegram to store bytes for cross-bot serving
            try
            {
                var fileInfo = await bot.GetFile(photo.FileId);
                using var ms = new MemoryStream();
                await bot.DownloadFile(fileInfo, ms);
                c.DraftPosterFileContent = ms.ToArray();
                c.DraftPosterMimeType = "image/jpeg"; // Telegram photos are JPEG
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to download poster file {FileId}", photo.FileId);
            }

            await AskGuideCountAsync(chatId, c);
            return;
        }

        switch (c.Step)
        {
            case AdminStep.EvtName when text.Length > 0:
                if (c.EditingEventIndex >= 0)
                {
                    await UpdateEventFieldAsync(chatId, c, "Name", text);
                    break;
                }
                c.DraftName = text;
                c.Step = AdminStep.EvtDesc;
                await bot.SendMessage(chatId, S("wizard_desc"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtDesc:
                if (c.EditingEventIndex >= 0)
                {
                    await UpdateEventFieldAsync(chatId, c, "DescriptionText", text);
                    break;
                }
                c.DraftDesc = text;
                c.Step = AdminStep.EvtCapacity;
                await bot.SendMessage(chatId, S("wizard_capacity"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtCapacity:
                if (text.Trim() is "00" or "۰۰")
                {
                    c.DraftCapacity = null;
                }
                else if (!int.TryParse(text.Trim(), out var cap) || cap <= 0)
                {
                    await bot.SendMessage(chatId, S("wizard_capacity_bad"));
                    return;
                }
                else
                {
                    c.DraftCapacity = cap;
                }

                if (c.EditingEventIndex >= 0)
                {
                    await UpdateEventFieldAsync(chatId, c, "Capacity", c.DraftCapacity);
                    break;
                }

                c.Step = AdminStep.EvtPrice;
                await bot.SendMessage(chatId, S("wizard_price"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtPrice:
                if (!long.TryParse(text.Trim(), out var price) || price < 0)
                {
                    await bot.SendMessage(chatId, S("wizard_price_bad"));
                    return;
                }
                c.DraftPrice = price;

                if (c.EditingEventIndex >= 0)
                {
                    await UpdateEventFieldAsync(chatId, c, "PriceRial", c.DraftPrice);
                    break;
                }

                c.Step = AdminStep.EvtDate;
                await bot.SendMessage(chatId, S("wizard_date"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtDate:
                if (c.EditingEventIndex >= 0)
                {
                    await UpdateEventFieldAsync(chatId, c, "DateText", text);
                    break;
                }
                c.DraftDate = text;
                c.Step = AdminStep.EvtTime;
                await bot.SendMessage(chatId, S("wizard_time"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtTime:
                if (c.EditingEventIndex >= 0)
                {
                    await UpdateEventFieldAsync(chatId, c, "TimeText", text);
                    break;
                }
                c.DraftTime = text;
                c.Step = AdminStep.EvtLocation;
                await bot.SendMessage(chatId, S("wizard_location"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtLocation:
                if (c.EditingEventIndex >= 0)
                {
                    await UpdateEventFieldAsync(chatId, c, "LocationText", text);
                    break;
                }
                c.DraftLocation = text;
                c.Step = AdminStep.EvtPoster;
                await bot.SendMessage(chatId, S("wizard_poster"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtPoster:
                // Text here means «رد» (skip poster) — the wizard MUST continue
                // (bugfix: it previously fell through to the menu and died).
                if (c.EditingEventIndex >= 0)
                {
                    // For edit, just skip poster change and go back to manage view
                    await bot.SendMessage(chatId, "⏭️ پوستر بدون تغییر ماند.");
                    c.EditingEventIndex = -1;
                    c.Step = AdminStep.None;
                    await ShowEventManageAsync(chatId, c.EditingEventIndex);
                    break;
                }
                await AskGuideCountAsync(chatId, c);
                break;

            case AdminStep.EvtGuideCount:
                if (!int.TryParse(text.Trim(), out var gc) || gc is < 0 or > 10)
                {
                    await bot.SendMessage(chatId, S("wizard_guidecount_bad"));
                    return;
                }
                c.GuideCount = gc;
                if (gc == 0)
                {
                    await CreateEventAsync(chatId, c);
                }
                else
                {
                    c.Step = AdminStep.GuideTitle;
                    await bot.SendMessage(chatId, S("wizard_guide_title", c.Guides.Count + 1),
                        replyMarkup: CancelKeyboard());
                }
                break;

            case AdminStep.GuideTitle:
                c.CurrentGuideTitle = text;
                c.Step = AdminStep.GuideContent;
                await bot.SendMessage(chatId, S("wizard_guide_content"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.GuideContent:
                c.Guides.Add(new GuideSectionDto(c.CurrentGuideTitle, text, null, c.Guides.Count));
                if (c.Guides.Count < c.GuideCount)
                {
                    c.Step = AdminStep.GuideTitle;
                    await bot.SendMessage(chatId, S("wizard_guide_title", c.Guides.Count + 1),
                        replyMarkup: CancelKeyboard());
                }
                else
                {
                    await CreateEventAsync(chatId, c);
                }
                break;

            case AdminStep.PayRejectReason:
                await api.PostAsync<object>($"api/payments/{c.RejectPaymentId}/reject",
                    new { Reason = text }, actorTelegramId: chatId, isAdmin: true);
                conversations.Clear(chatId);
                await bot.SendMessage(chatId, S("pay_rejected_done"));
                await ShowMainMenuAsync(chatId);
                break;

            case AdminStep.EditRejectReason:
                await api.PostAsync<object>($"api/registration-edit-requests/{c.RejectEditId}/reject",
                    new { Reason = text }, actorTelegramId: chatId, isAdmin: true);
                conversations.Clear(chatId);
                await bot.SendMessage(chatId, S("edit_approved_done").Replace("تأیید", "رد"));
                await ShowMainMenuAsync(chatId);
                break;

            case AdminStep.BcastText when text.Length > 0:
                c.BcastText = text;
                c.Step = AdminStep.BcastConfirm;
                await PreviewBroadcastAsync(chatId, c);
                break;

            // ---- Admin-account management (spec §3/§5.2) ----
            case AdminStep.AdminAddTgId:
                if (!long.TryParse(text.Trim(), out var newTg) || newTg <= 0)
                {
                    await bot.SendMessage(chatId, S("admins_tg_bad"));
                    return;
                }
                c.NewAdminTgId = newTg;
                c.Step = AdminStep.AdminAddUsername;
                await bot.SendMessage(chatId, S("admins_username_prompt"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.AdminAddUsername:
                await api.PostAsync<object>("api/settings/admins",
                    new { telegramUserId = c.NewAdminTgId, username = text },
                    actorTelegramId: chatId, isAdmin: true);
                gate.Invalidate(c.NewAdminTgId);
                conversations.Clear(chatId);
                await bot.SendMessage(chatId, S("admins_added"));
                await ShowAdminsMenuAsync(chatId);
                break;

            case AdminStep.AdminEditUsername:
                await api.PatchAsync<object>($"api/settings/admins/{c.EditAdminId}",
                    new { username = text }, actorTelegramId: chatId, isAdmin: true);
                conversations.Clear(chatId);
                await bot.SendMessage(chatId, S("admins_username_updated"));
                await ShowAdminsMenuAsync(chatId);
                break;

            // ---- Settings flows (§13) ----
            case AdminStep.PayAddTitle when text.Length > 0:
                c.DraftPayTitle = text;
                c.Step = AdminStep.PayAddBank;
                await bot.SendMessage(chatId, S("payadd_bank"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.PayAddBank:
                c.DraftPayBank = text;
                c.Step = AdminStep.PayAddCard;
                await bot.SendMessage(chatId, S("payadd_card"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.PayAddCard:
                await api.PostAsync<object>("api/settings/payment-methods",
                    new { Title = c.DraftPayTitle, BankName = c.DraftPayBank, CardNumber = text },
                    actorTelegramId: chatId, isAdmin: true);
                conversations.Clear(chatId);
                await bot.SendMessage(chatId, S("payadd_done"));
                await ShowSettingsMenuAsync(chatId);
                break;

            case AdminStep.ContactValue:
                await api.PostAsync<object>("api/settings/contacts",
                    new { Type = c.ContactType, Value = text },
                    actorTelegramId: chatId, isAdmin: true);
                conversations.Clear(chatId);
                await bot.SendMessage(chatId, S("contact_added"));
                await ShowSettingsMenuAsync(chatId);
                break;

            case AdminStep.ChannelTitle:
                c.DraftChannelTitle = text;
                c.Step = AdminStep.ChannelUrl;
                await bot.SendMessage(chatId, S("channel_url_prompt"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.ChannelUrl:
                await api.PostAsync<object>("api/settings/channels",
                    new { Title = c.DraftChannelTitle, TelegramUrl = text },
                    actorTelegramId: chatId, isAdmin: true);
                conversations.Clear(chatId);
                await bot.SendMessage(chatId, S("channel_added"));
                await ShowSettingsMenuAsync(chatId);
                break;

            case AdminStep.SetValidMin:
                if (!text.Trim().StartsWith(S("inv_keep"), StringComparison.Ordinal))
                {
                    if (!int.TryParse(text.Trim(), out var v) || v <= 0)
                    {
                        await bot.SendMessage(chatId, S("inv_bad_number"));
                        return;
                    }
                    await api.PatchAsync<object>("api/settings",
                        new { InvoiceValidInMinutes = v }, actorTelegramId: chatId, isAdmin: true);
                }
                c.Step = AdminStep.SetWarnMin;
                await bot.SendMessage(chatId, S("inv_warn_prompt"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.SetWarnMin:
                if (!text.Trim().StartsWith(S("inv_keep"), StringComparison.Ordinal))
                {
                    if (!int.TryParse(text.Trim(), out var v) || v <= 0)
                    {
                        await bot.SendMessage(chatId, S("inv_bad_number"));
                        return;
                    }
                    await api.PatchAsync<object>("api/settings",
                        new { InvoiceExpirationWarningInMinutes = v }, actorTelegramId: chatId, isAdmin: true);
                }
                c.Step = AdminStep.SetRemHours;
                await bot.SendMessage(chatId, S("inv_remind_prompt"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.SetRemHours:
                if (!text.Trim().StartsWith(S("inv_keep"), StringComparison.Ordinal))
                {
                    if (!int.TryParse(text.Trim(), out var v) || v <= 0)
                    {
                        await bot.SendMessage(chatId, S("inv_bad_number"));
                        return;
                    }
                    await api.PatchAsync<object>("api/settings",
                        new { EventReminderHours = v }, actorTelegramId: chatId, isAdmin: true);
                }
                conversations.Clear(chatId);
                await bot.SendMessage(chatId, S("inv_saved"));
                await ShowMainMenuAsync(chatId);
                break;

            // ---- Discount flows (§8.3) ----
            case AdminStep.DiscCode when text.Length > 0:
                c.DiscCode = text.Trim().ToUpperInvariant();
                c.Step = AdminStep.DiscValueTypeChoice;
                await bot.SendMessage(chatId, S("disc_type_prompt"),
                    replyMarkup: new InlineKeyboardMarkup([
                        [InlineKeyboardButton.WithCallbackData(S("disc_type_percent"), "dtype:0"),
                         InlineKeyboardButton.WithCallbackData(S("disc_type_fixed"), "dtype:1")],
                        [InlineKeyboardButton.WithCallbackData(S("cancel_btn"), "home")]
                    ]));
                break;

            case AdminStep.DiscValue:
                if (!long.TryParse(text.Trim(), out var discVal) || discVal <= 0)
                {
                    await bot.SendMessage(chatId, S("inv_bad_number"));
                    return;
                }
                c.DiscValue = discVal;
                if (c.DiscScope == 1)
                {
                    c.Step = AdminStep.DiscTarget;
                    await bot.SendMessage(chatId, S("disc_target_prompt"), replyMarkup: CancelKeyboard());
                }
                else
                {
                    await CreateDiscountAsync(chatId, c);
                }
                break;

            case AdminStep.DiscTarget when text.Length > 0:
                c.DiscTarget = text.Trim();
                await CreateDiscountAsync(chatId, c);
                break;

            default:
                await RouteMenuAsync(chatId, text);
                break;
        }
    }

    /// <summary>Persistent admin navigation (spec §10 ReplyKeyboard rule).</summary>
    private async Task ShowMainMenuAsync(long chatId)
    {
        await bot.SendMessage(chatId, S("admin_panel_title"),
            replyMarkup: new ReplyKeyboardMarkup([
                [S("new_event_btn")],
                [S("menu_events")],
                [S("disc_title"), S("menu_payment_history")],
                [S("menu_payments"), S("menu_edits")],
                [S("menu_broadcast"), S("menu_settings")]
            ]) { ResizeKeyboard = true });
    }

    private async Task RouteMenuAsync(long chatId, string text)
    {
        switch (text)
        {
            case var t when t == S("new_event_btn"):
                await StartWizardAsync(chatId);
                break;
            case var t when t == S("menu_events"):
                await ShowEventsAsync(chatId, 1);
                break;
            case var t when t == S("menu_payments"):
                await ShowPendingPaymentsAsync(chatId);
                break;
            case var t when t == S("menu_edits"):
                await ShowPendingEditsAsync(chatId);
                break;
            case var t when t == S("menu_broadcast"):
                await BeginBroadcastAsync(chatId, type: 0, Guid.Empty);
                break;
            case var t when t == S("menu_settings"):
                await ShowSettingsMenuAsync(chatId);
                break;
            case var t when t == S("disc_title"):
                await ShowDiscountsMenuAsync(chatId);
                break;
            case var t when t == S("menu_payment_history"):
                await ShowPaymentHistoryEventsAsync(chatId, 1);
                break;
            default:
                await ShowMainMenuAsync(chatId);
                break;
        }
    }

    /// <summary>Starts the create-event wizard with its first prompt (fixes the dead button).</summary>
    private async Task StartWizardAsync(long chatId)
    {
        var c = conversations.For(chatId);
        c.Step = AdminStep.EvtName;
        c.DraftPosterFileId = null;
        c.Guides.Clear();
        await bot.SendMessage(chatId, S("wizard_name"), replyMarkup: CancelKeyboard());
    }

    /// <summary>Prompts for the number of guide sections after the poster step.</summary>
    private async Task AskGuideCountAsync(long chatId, AdminConversation c)
    {
        c.Step = AdminStep.EvtGuideCount;
        await bot.SendMessage(chatId, S("wizard_guidecount"), replyMarkup: CancelKeyboard());
    }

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
        c.Step = AdminStep.EvtName;
        await bot.SendMessage(chatId, S("wizard_name"), replyMarkup: CancelKeyboard());
    }

    private async Task StartEditPriceAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.Step = AdminStep.EvtPrice;
        await bot.SendMessage(chatId, S("wizard_price"), replyMarkup: CancelKeyboard());
    }

    private async Task StartEditCapacityAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.Step = AdminStep.EvtCapacity;
        await bot.SendMessage(chatId, S("wizard_capacity"), replyMarkup: CancelKeyboard());
    }

    private async Task StartEditDescriptionAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.Step = AdminStep.EvtDesc;
        await bot.SendMessage(chatId, S("wizard_desc"), replyMarkup: CancelKeyboard());
    }

    private async Task StartEditPosterAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.EventCache.Count) return;
        c.EditingEventIndex = idx;
        c.Step = AdminStep.EvtPoster;
        await bot.SendMessage(chatId, S("wizard_poster"), replyMarkup: CancelKeyboard());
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
                PosterFileId = c.DraftPosterFileId,
                PosterFileContent = c.DraftPosterFileContent,
                PosterMimeType = c.DraftPosterMimeType,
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
            var card = S("pay_item", i + 1, p.PayerName, p.EventName,
                Ui.FormatPrice(p.Amount), p.ReceiptFileCount);
            var markup = new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData(S("pay_approve_btn"), $"payok:{i}"),
                 InlineKeyboardButton.WithCallbackData(S("pay_reject_btn"), $"payrej:{i}")]
            ]);

            try
            {
                var files = await api.GetAsync<List<string>>($"api/payments/{p.PaymentId}/receipts",
                    actorTelegramId: chatId, isAdmin: true) ?? [];

                if (files.Count == 1)
                {
                    // Single photo + review card merged as its caption.
                    await bot.SendPhoto(chatId, files[0], caption: card, replyMarkup: markup);
                    continue;
                }

                if (files.Count > 1)
                {
                    // Telegram API limitation: albums cannot carry buttons —
                    // album first, card immediately after.
                    await bot.SendMediaGroup(chatId,
                        files.Take(10).Select(f => (Telegram.Bot.Types.IAlbumInputMedia)new Telegram.Bot.Types.InputMediaPhoto(f)));
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not render receipts for payment {PaymentId}", p.PaymentId);
            }

            await bot.SendMessage(chatId, card, replyMarkup: markup);
        }
    }

    // ---- Edit-request review -----------------------------------------------------------------

    private async Task ShowPendingEditsAsync(long chatId)
    {
        var pending = await api.GetAsync<List<PendingEditRequestDto>>("api/registration-edit-requests/pending",
            actorTelegramId: chatId, isAdmin: true) ?? [];

        var c = conversations.For(chatId);
        c.EditCache = pending;

        if (pending.Count == 0)
        {
            await bot.SendMessage(chatId, S("edits_none"));
            return;
        }

        foreach (var (er, i) in pending.Select((er, i) => (er, i)))
        {
            await bot.SendMessage(chatId,
                S("edit_item", i + 1, er.RequesterName, er.CreatedAt),
                replyMarkup: new InlineKeyboardMarkup([
                    [InlineKeyboardButton.WithCallbackData(S("edit_approve_btn"), $"edok:{i}"),
                     InlineKeyboardButton.WithCallbackData(S("edit_reject_btn"), $"edrej:{i}")]
                ]));
        }
    }

    // ---- Participants (§11.3) -------------------------------------------------------------

    private async Task ShowParticipantsAsync(long chatId, AdminConversation c, int eventIdx, int page)
    {
        if (eventIdx < 0 || eventIdx >= c.EventCache.Count)
        {
            return;
        }

        var eventId = c.EventCache[eventIdx].Id;
        c.PartsEventId = eventId;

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

        buttons.Add([InlineKeyboardButton.WithCallbackData(S("part_back"), $"evparts:0:1")]);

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
        c.RejectEditId = p.RegistrationParticipantId;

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
        var rpId = c.RejectEditId;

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

    // ---- Callback router ------------------------------------------------------------------------

    private async Task HandleCallbackAsync(CallbackQuery callback)
    {
        var data = callback.Data ?? string.Empty;
        var chatId = callback.Message?.Chat.Id ?? 0;
        var c = conversations.For(chatId);

        switch (data)
        {
            case "home":
                await bot.AnswerCallbackQuery(callback.Id);
                conversations.Clear(chatId);
                await ShowMainMenuAsync(chatId);
                break;

            case var d when d.StartsWith("admev:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowEventsAsync(chatId, int.Parse(d[6..]));
                break;

            case "newevent":
                await bot.AnswerCallbackQuery(callback.Id);
                await StartWizardAsync(chatId);
                break;

            case var d when d.StartsWith("evm:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowEventManageAsync(chatId, int.Parse(d[4..]));
                break;

            case var d when d.StartsWith("evtlink:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await SendEventLinkAsync(chatId, int.Parse(d[8..]));
                break;

            case var d when d.StartsWith("evcomplete:"):
                await bot.AnswerCallbackQuery(callback.Id, S("evt_completed"));
                await CompleteCachedEventAsync(chatId, c, int.Parse(d[11..]), cancel: false);
                break;

            case var d when d.StartsWith("evcancel:"):
                await bot.AnswerCallbackQuery(callback.Id, S("evt_cancelled_toast"));
                await CompleteCachedEventAsync(chatId, c, int.Parse(d[9..]), cancel: true);
                break;

            case var d when d.StartsWith("evparts:") && d.Count(ch => ch == ':') == 2:
            {
                var parts = d.Split(':');
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowParticipantsAsync(chatId, c, int.Parse(parts[1]), int.Parse(parts[2]));
                break;
            }

            case var d when d.StartsWith("evbcast:"):
                await bot.AnswerCallbackQuery(callback.Id);
                {
                    var idx = int.Parse(d[8..]);
                    await BeginBroadcastAsync(chatId, type: 1, c.EventCache[idx].Id);
                }
                break;

            case var d when d.StartsWith("evedit_title:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await StartEditTitleAsync(chatId, c, int.Parse(d[13..]));
                break;

            case var d when d.StartsWith("evedit_price:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await StartEditPriceAsync(chatId, c, int.Parse(d[13..]));
                break;

            case var d when d.StartsWith("evedit_capacity:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await StartEditCapacityAsync(chatId, c, int.Parse(d[16..]));
                break;

            case var d when d.StartsWith("evedit_desc:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await StartEditDescriptionAsync(chatId, c, int.Parse(d[12..]));
                break;

            case var d when d.StartsWith("evedit_poster:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await StartEditPosterAsync(chatId, c, int.Parse(d[14..]));
                break;

            case var d when d.StartsWith("evdelete:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ConfirmDeleteEventAsync(chatId, c, int.Parse(d[9..]));
                break;

            case var d when d.StartsWith("evdelete_yes:"):
                await bot.AnswerCallbackQuery(callback.Id, S("evt_cancelled_toast"));
                await DeleteEventAsync(chatId, c, int.Parse(d[13..]));
                break;

            case var d when d.StartsWith("evdelete_no:"):
                await bot.AnswerCallbackQuery(callback.Id);
                c.EditingEventIndex = -1;
                await ShowEventManageAsync(chatId, int.Parse(d[12..]));
                break;

            case var d when d.StartsWith("partsel:"):
                await ShowParticipantActionsAsync(callback, int.Parse(d[8..]));
                break;

            case var d when d.StartsWith("partdel:"):
                await AskRefundConfirmAsync(callback, int.Parse(d[8..]));
                break;

            case var d when d.StartsWith("refund:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await CompleteRemovalAsync(callback, d.EndsWith("yes"));
                break;

            case var d when d.StartsWith("partblock:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await BlockAsync(callback, int.Parse(d[10..]), block: true);
                break;

            case var d when d.StartsWith("payok:"):
                await ApproveCachedPaymentAsync(chatId, c, int.Parse(d[6..]));
                await bot.AnswerCallbackQuery(callback.Id, S("pay_approved"));
                break;

            case var d when d.StartsWith("payrej:"):
                await bot.AnswerCallbackQuery(callback.Id);
                {
                    var idx = int.Parse(d[7..]);
                    c.RejectPaymentId = c.PayCache[idx].PaymentId;
                    c.Step = AdminStep.PayRejectReason;
                    await bot.SendMessage(chatId, S("pay_reject_reason"), replyMarkup: CancelKeyboard());
                }
                break;

            case var d when d.StartsWith("edok:"):
                await bot.AnswerCallbackQuery(callback.Id, S("done_toast"));
                await api.PostAsync<object>(
                    $"api/registration-edit-requests/{c.EditCache[int.Parse(d[5..])].EditRequestId}/approve",
                    new { }, actorTelegramId: chatId, isAdmin: true);
                await bot.SendMessage(chatId, S("edit_approved_done"));
                break;

            case var d when d.StartsWith("edrej:"):
                await bot.AnswerCallbackQuery(callback.Id);
                {
                    var idx = int.Parse(d[6..]);
                    c.RejectEditId = c.EditCache[idx].EditRequestId;
                    c.Step = AdminStep.EditRejectReason;
                    await bot.SendMessage(chatId, S("edit_reject_reason"), replyMarkup: CancelKeyboard());
                }
                break;

            case "bcsend":
                await bot.AnswerCallbackQuery(callback.Id, S("bc_send_btn"));
                await QueueBroadcastAsync(chatId, c);
                break;

            case "bcedit":
                await bot.AnswerCallbackQuery(callback.Id);
                c.Step = AdminStep.BcastText;
                await bot.SendMessage(chatId, S("bc_edit_prompt"), replyMarkup: CancelKeyboard());
                break;

            case "bccancel":
                await bot.AnswerCallbackQuery(callback.Id);
                conversations.Clear(chatId);
                await bot.SendMessage(chatId, S("cancelled"));
                await ShowMainMenuAsync(chatId);
                break;

            // ---- Settings ----
            case "setmenu":
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowSettingsMenuAsync(chatId);
                break;
            case "dmenu":
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowDiscountsMenuAsync(chatId);
                break;
            case "dpub":
                await StartDiscountAsync(callback, 0);
                break;
            case "dper":
                await StartDiscountAsync(callback, 1);
                break;
            case "dlist":
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowDiscountListAsync(chatId);
                break;
            case var d when d.StartsWith("dtype:"):
                await bot.AnswerCallbackQuery(callback.Id);
                c.DiscIsPercent = d[6..] == "0";
                c.Step = AdminStep.DiscValue;
                await bot.SendMessage(chatId, S("disc_value_prompt"), replyMarkup: CancelKeyboard());
                break;
            case var d when d.StartsWith("ddisable:"):
                await bot.AnswerCallbackQuery(callback.Id, S("done_toast"));
                {
                    var idx = int.Parse(d[9..]);
                    if (idx < c.DiscountCache.Count)
                    {
                        await api.PostAsync<object>($"api/discounts/{c.DiscountCache[idx].Id}/disable",
                            new { }, actorTelegramId: chatId, isAdmin: true);
                    }
                }
                await ShowDiscountListAsync(chatId);
                break;
            case var d when d.StartsWith("ddetail:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowDiscountDetailAsync(chatId, int.Parse(d[8..]));
                break;
            case var d when d.StartsWith("ddel:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await DeleteDiscountAsync(chatId, int.Parse(d[5..]));
                break;
            case "setpay":
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowPayAdminAsync(chatId);
                break;
            case "payadd":
                await StartPayAddAsync(callback);
                break;
            case var d when d.StartsWith("paydel:"):
                await DeletePayAsync(callback, int.Parse(d[7..]));
                break;
            case var d when d.StartsWith("paydef:"):
                await SetDefaultPayAsync(callback, int.Parse(d[7..]));
                break;
            case "setcontact":
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowContactAdminAsync(chatId);
                break;
            case var d when d.StartsWith("ctype:"):
                await bot.AnswerCallbackQuery(callback.Id);
                {
                    c.ContactType = int.Parse(d[6..]);
                    c.Step = AdminStep.ContactValue;
                    await bot.SendMessage(chatId, S("contact_value_prompt"), replyMarkup: CancelKeyboard());
                }
                break;
            case var d when d.StartsWith("cdel:"):
                await DeleteContactAsync(callback, int.Parse(d[5..]));
                break;
            case "setchannels":
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowChannelAdminAsync(chatId);
                break;
            case "chadd":
                await bot.AnswerCallbackQuery(callback.Id);
                {
                    c.Step = AdminStep.ChannelTitle;
                    await bot.SendMessage(chatId, S("channel_title_prompt"), replyMarkup: CancelKeyboard());
                }
                break;
            case var d when d.StartsWith("chview:"):
                await ShowChannelDeleteViewAsync(callback, int.Parse(d[7..]));
                break;
            case var d when d.StartsWith("chdel:"):
                await DeleteChannelAsync(callback, int.Parse(d[6..]));
                break;
            case "setinv":
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowInvoiceSettingsAsync(chatId);
                break;
            case "setadmins":
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowAdminsMenuAsync(chatId);
                break;
            case "adminsadd":
                await bot.AnswerCallbackQuery(callback.Id);
                {
                    c.Step = AdminStep.AdminAddTgId;
                    await bot.SendMessage(chatId, S("admins_tg_prompt"), replyMarkup: CancelKeyboard());
                }
                break;
            case var d when d.StartsWith("adminsdel:"):
                await DeleteAdminAsync(chatId, c, Guid.Parse(d[10..]));
                break;
            case var d when d.StartsWith("adminsedit:"):
                await bot.AnswerCallbackQuery(callback.Id);
                {
                    c.EditAdminId = Guid.Parse(d[11..]);
                    c.Step = AdminStep.AdminEditUsername;
                    await bot.SendMessage(chatId, S("admins_new_username"), replyMarkup: CancelKeyboard());
                }
                break;
            case var d when d.StartsWith("adminstoggle:"):
                await ToggleAdminAsync(chatId, c, Guid.Parse(d[13..]));
                break;

            // ---- Payment history (سوابق پرداخت) ----
            case var d when d.StartsWith("hist_ev:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowPaymentHistoryEventsAsync(chatId, int.Parse(d[8..]));
                break;

            case var d when d.StartsWith("hist_parts:"):
                {
                    var parts = d.Split(':');
                    await bot.AnswerCallbackQuery(callback.Id);
                    await ShowPaymentHistoryParticipantsAsync(chatId, int.Parse(parts[1]), int.Parse(parts[2]));
                    break;
                }

            case var d when d.StartsWith("hist_pay:"):
                {
                    var parts = d.Split(':');
                    await bot.AnswerCallbackQuery(callback.Id);
                    await ShowParticipantPaymentsAsync(chatId, int.Parse(parts[1]), int.Parse(parts[2]));
                    break;
                }
        }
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

    private async Task ApproveCachedPaymentAsync(long chatId, AdminConversation c, int idx)
    {
        if (idx < 0 || idx >= c.PayCache.Count)
        {
            return;
        }

        await api.PostAsync<object>($"api/payments/{c.PayCache[idx].PaymentId}/approve",
            new { }, actorTelegramId: chatId, isAdmin: true);
    }

    // ---- Payment history (سوابق پرداخت) -------------------------------------------------

    private async Task ShowPaymentHistoryEventsAsync(long chatId, int page)
    {
        var events = await api.GetAsync<PagedResult<EventSummaryDto>>($"api/events?page={page}&pageSize={PageSize}",
            actorTelegramId: chatId, isAdmin: true);
        if (events is null || events.Items.Count == 0)
        {
            await bot.SendMessage(chatId, S("events_none"));
            return;
        }

        var c = conversations.For(chatId);
        c.HistoryEventCache = events.Items.ToList();

        var rows = c.HistoryEventCache
            .Select((e, i) => new[] { InlineKeyboardButton.WithCallbackData($"{StatusIcon(e.Status)} {e.Name}", $"hist_parts:{i}:1") })
            .ToList();

        var nav = new List<InlineKeyboardButton>();
        if (page > 1) nav.Add(InlineKeyboardButton.WithCallbackData("◀️ قبلی", $"hist_ev:{page - 1}"));
        if (page < events.TotalPages) nav.Add(InlineKeyboardButton.WithCallbackData("بعدی ▶️", $"hist_ev:{page + 1}"));
        if (nav.Count > 0) rows.Add(nav.ToArray());

        await bot.SendMessage(chatId, S("hist_title"),
            replyMarkup: new InlineKeyboardMarkup(rows));
    }

    private async Task ShowPaymentHistoryParticipantsAsync(long chatId, int eventIdx, int page)
    {
        var c = conversations.For(chatId);
        if (eventIdx < 0 || eventIdx >= c.HistoryEventCache.Count) return;
        var eventId = c.HistoryEventCache[eventIdx].Id;
        c.HistoryEventId = eventId;

        var page_ = await api.GetAsync<PagedResult<EventParticipantDto>>(
            $"api/events/{eventId}/participants?page={page}&pageSize={PageSize}",
            actorTelegramId: chatId, isAdmin: true);

        if (page_ is null || page_.Items.Count == 0)
        {
            await bot.SendMessage(chatId, S("parts_none"));
            return;
        }

        c.HistoryPartCache = page_.Items.ToList();

        var rows = c.HistoryPartCache
            .Select((p, i) => new[] { InlineKeyboardButton.WithCallbackData($"{(p.IsMain ? "⭐" : "👤")} {p.FirstName} {p.LastName}", $"hist_pay:{i}:0") })
            .ToList();

        var nav = new List<InlineKeyboardButton>();
        if (page > 1) nav.Add(InlineKeyboardButton.WithCallbackData("◀️ قبلی", $"hist_parts:{eventIdx}:{page - 1}"));
        if (page < page_.TotalPages) nav.Add(InlineKeyboardButton.WithCallbackData("بعدی ▶️", $"hist_parts:{eventIdx}:{page + 1}"));
        if (nav.Count > 0) rows.Add(nav.ToArray());
        rows.Add([InlineKeyboardButton.WithCallbackData(S("hist_back_events"), "hist_ev:1")]);

        await bot.SendMessage(chatId, S("hist_parts_title", c.HistoryEventCache[eventIdx].Name),
            replyMarkup: new InlineKeyboardMarkup(rows));
    }

    private async Task ShowParticipantPaymentsAsync(long chatId, int partIdx, int dummy)
    {
        var c = conversations.For(chatId);
        if (partIdx < 0 || partIdx >= c.HistoryPartCache.Count) return;
        var p = c.HistoryPartCache[partIdx];
        if (p.BotUserId is null) { await bot.SendMessage(chatId, S("hist_no_payments")); return; }

        var payments = await api.GetAsync<List<PaymentHistoryDto>>(
            $"api/payments/history?eventId={c.HistoryEventId}&botUserId={p.BotUserId}",
            actorTelegramId: chatId, isAdmin: true) ?? [];

        if (payments.Count == 0)
        {
            await bot.SendMessage(chatId, S("hist_no_payments"));
            return;
        }

        foreach (var pay in payments)
        {
            var statusText = pay.Status == "Approved" ? S("hist_pay_status_approved")
                : pay.Status == "Rejected" ? S("hist_pay_status_rejected")
                : S("hist_pay_status_pending");
            var card = S("hist_pay_item", p.FirstName + " " + p.LastName, Ui.FormatPrice(pay.Amount), statusText, pay.SubmittedAt?.ToLocalTime().ToString("yyyy/MM/dd HH:mm") ?? "-");

            try
            {
                var fileIds = await api.GetAsync<List<string>>($"api/payments/{pay.PaymentId}/receipts",
                    actorTelegramId: chatId, isAdmin: true) ?? [];

                if (fileIds.Count == 1)
                {
                    var fileBytes = await api.GetFileBytesAsync($"api/payments/{pay.PaymentId}/receipt-files/0",
                        actorTelegramId: chatId, isAdmin: true);
                    if (fileBytes is not null)
                    {
                        using var ms = new MemoryStream(fileBytes);
                        await bot.SendPhoto(chatId, InputFile.FromStream(ms, "receipt.jpg"), caption: card);
                        continue;
                    }
                }
                if (fileIds.Count > 1)
                {
                    var media = new List<IAlbumInputMedia>();
                    for (int i = 0; i < Math.Min(fileIds.Count, 10); i++)
                    {
                        var fileBytes = await api.GetFileBytesAsync($"api/payments/{pay.PaymentId}/receipt-files/{i}",
                            actorTelegramId: chatId, isAdmin: true);
                        if (fileBytes is not null)
                        {
                            var ms = new MemoryStream(fileBytes);
                            media.Add(new InputMediaPhoto(InputFile.FromStream(ms, $"receipt_{i}.jpg")) { Caption = i == 0 ? card : null });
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
                logger.LogWarning(ex, "Could not render history receipts for payment {PaymentId}", pay.PaymentId);
            }

            await bot.SendMessage(chatId, card);
        }

        await bot.SendMessage(chatId, S("hist_back_parts"),
            replyMarkup: new InlineKeyboardMarkup([
                [InlineKeyboardButton.WithCallbackData(S("hist_back_events"), "hist_ev:1")]
            ]));
    }
}



