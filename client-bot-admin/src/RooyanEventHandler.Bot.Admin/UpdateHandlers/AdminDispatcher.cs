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
            
            // Admin bot gets its own file_id first
            c.DraftPosterAdminFileId = photo.FileId;
            
            // Download bytes to forward to client bot
            byte[]? photoBytes = null;
            try
            {
                var fileInfo = await bot.GetFile(photo.FileId);
                using var ms = new MemoryStream();
                await bot.DownloadFile(fileInfo, ms);
                photoBytes = ms.ToArray();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to download poster file {FileId}", photo.FileId);
            }

            // Forward to client bot to get its file_id
            if (photoBytes != null)
            {
                var clientFileId = await api.UploadPhotoForClientBotAsync(photoBytes, chatId);
                if (!string.IsNullOrEmpty(clientFileId))
                {
                    c.DraftPosterClientFileId = clientFileId;
                }
            }

            // For edit mode: update and return to manage view
            if (c.EditingEventIndex >= 0)
            {
                if (!string.IsNullOrEmpty(c.DraftPosterAdminFileId))
                    await UpdateEventFieldAsync(chatId, c, "PosterAdminFileId", c.DraftPosterAdminFileId);
                if (!string.IsNullOrEmpty(c.DraftPosterClientFileId))
                    await UpdateEventFieldAsync(chatId, c, "PosterClientFileId", c.DraftPosterClientFileId);
                c.DraftPosterAdminFileId = null;
                c.DraftPosterClientFileId = null;
                return;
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

            // ---- Edit-event wizard steps ----
            case AdminStep.EditSelectField:
                // Handled by callback router
                break;

            case AdminStep.EditEvtName when text.Length > 0:
                await UpdateEventFieldAsync(chatId, c, "Name", text);
                c.EditStep++;
                if (c.EditStep <= c.EditTotalSteps)
                {
                    c.Step = AdminStep.EditEvtDesc;
                    await bot.SendMessage(chatId,
                        S("edit_step", c.EditStep, c.EditTotalSteps) + "\n" + S("edit_desc_prompt"),
                        replyMarkup: CancelKeyboard());
                }
                else
                {
                    await FinishEditAsync(chatId, c);
                }
                break;

            case AdminStep.EditEvtDesc:
                await UpdateEventFieldAsync(chatId, c, "DescriptionText", text);
                c.EditStep++;
                if (c.EditStep <= c.EditTotalSteps)
                {
                    c.Step = AdminStep.EditEvtCapacity;
                    await bot.SendMessage(chatId,
                        S("edit_step", c.EditStep, c.EditTotalSteps) + "\n" + S("edit_capacity_prompt"),
                        replyMarkup: CancelKeyboard());
                }
                else
                {
                    await FinishEditAsync(chatId, c);
                }
                break;

            case AdminStep.EditEvtCapacity:
                if (text.Trim() is "00" or "۰۰")
                {
                    await UpdateEventFieldAsync(chatId, c, "Capacity", (int?)null);
                }
                else if (int.TryParse(text.Trim(), out var editCap) && editCap > 0)
                {
                    await UpdateEventFieldAsync(chatId, c, "Capacity", editCap);
                }
                else
                {
                    await bot.SendMessage(chatId, S("wizard_capacity_bad"));
                    break;
                }
                c.EditStep++;
                if (c.EditStep <= c.EditTotalSteps)
                {
                    c.Step = AdminStep.EditEvtPrice;
                    await bot.SendMessage(chatId,
                        S("edit_step", c.EditStep, c.EditTotalSteps) + "\n" + S("edit_price_prompt"),
                        replyMarkup: CancelKeyboard());
                }
                else
                {
                    await FinishEditAsync(chatId, c);
                }
                break;

            case AdminStep.EditEvtPrice:
                if (long.TryParse(text.Trim(), out var editPrice) && editPrice >= 0)
                {
                    await UpdateEventFieldAsync(chatId, c, "PriceRial", editPrice);
                }
                else
                {
                    await bot.SendMessage(chatId, S("wizard_price_bad"));
                    break;
                }
                c.EditStep++;
                if (c.EditStep <= c.EditTotalSteps)
                {
                    c.Step = AdminStep.EditEvtDate;
                    await bot.SendMessage(chatId,
                        S("edit_step", c.EditStep, c.EditTotalSteps) + "\n" + "📅 تاریخ جدید را وارد کنید (مثلاً ۱۴۰۵/۰۶/۱۵):",
                        replyMarkup: CancelKeyboard());
                }
                else
                {
                    await FinishEditAsync(chatId, c);
                }
                break;

            case AdminStep.EditEvtDate:
                await UpdateEventFieldAsync(chatId, c, "DateText", text);
                c.EditStep++;
                if (c.EditStep <= c.EditTotalSteps)
                {
                    c.Step = AdminStep.EditEvtTime;
                    await bot.SendMessage(chatId,
                        S("edit_step", c.EditStep, c.EditTotalSteps) + "\n" + "⏰ ساعت جدید را وارد کنید (مثلاً ۱۸:۳۰):",
                        replyMarkup: CancelKeyboard());
                }
                else
                {
                    await FinishEditAsync(chatId, c);
                }
                break;

            case AdminStep.EditEvtTime:
                await UpdateEventFieldAsync(chatId, c, "TimeText", text);
                c.EditStep++;
                if (c.EditStep <= c.EditTotalSteps)
                {
                    c.Step = AdminStep.EditEvtLocation;
                    await bot.SendMessage(chatId,
                        S("edit_step", c.EditStep, c.EditTotalSteps) + "\n" + "📍 مکان جدید را وارد کنید:",
                        replyMarkup: CancelKeyboard());
                }
                else
                {
                    await FinishEditAsync(chatId, c);
                }
                break;

            case AdminStep.EditEvtLocation:
                await UpdateEventFieldAsync(chatId, c, "LocationText", text);
                c.EditStep++;
                if (c.EditStep <= c.EditTotalSteps)
                {
                    c.Step = AdminStep.EditEvtPoster;
                    await bot.SendMessage(chatId,
                        S("edit_step", c.EditStep, c.EditTotalSteps) + "\n" + S("edit_poster_prompt"),
                        replyMarkup: CancelKeyboard());
                }
                else
                {
                    await FinishEditAsync(chatId, c);
                }
                break;

            case AdminStep.EditEvtPoster:
                // Text means skip, photo handled above
                if (text is not ("رد" or "رد"))
                {
                    await bot.SendMessage(chatId, "فقط عکس بفرستید یا «رد» برای رد شدن.");
                }
                else
                {
                    c.EditStep++;
                }
                if (c.EditStep <= c.EditTotalSteps)
                {
                    await FinishEditAsync(chatId, c);
                }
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
        c.DraftPosterAdminFileId = null;
        c.DraftPosterClientFileId = null;
        c.Guides.Clear();
        await bot.SendMessage(chatId, S("wizard_name"), replyMarkup: CancelKeyboard());
    }

    /// <summary>Prompts for the number of guide sections after the poster step.</summary>
    private async Task AskGuideCountAsync(long chatId, AdminConversation c)
    {
        c.Step = AdminStep.EvtGuideCount;
        await bot.SendMessage(chatId, S("wizard_guidecount"), replyMarkup: CancelKeyboard());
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
}