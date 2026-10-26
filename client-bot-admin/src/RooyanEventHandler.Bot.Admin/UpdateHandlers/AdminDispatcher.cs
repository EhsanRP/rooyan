using Microsoft.Extensions.Logging;
using RooyanEventHandler.Bot.Admin.ApiClient;
using RooyanEventHandler.Bot.Admin.State;
using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Contracts.Platform;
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
            await bot.SendMessage(chatId.Value, ApiErrorText(ex));
        }
    }

    /// <summary>Maps backend envelope codes to Persian admin messages (spec §14).</summary>
    private static string ApiErrorText(AdminApiException ex) => BlockCodeText(ApiErrorCode(ex));

    /// <summary>Extracts the envelope Code from an API exception body.</summary>
    private static string ApiErrorCode(AdminApiException ex) => System.Text.RegularExpressions.Regex.Match(
        ex.Message, "\"Code\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;

    /// <summary>Persian text for a backend block/limit code (null/empty/unknown → generic).</summary>
    private static string BlockCodeText(string? code) => code switch
    {
        "PlanLimitExceeded" => S("err_plan_limit"),
        "SubscriptionGracePeriod" => S("err_subscription_grace"),
        "SubscriptionExpired" => S("err_subscription_expired"),
        "BotDeactivated" => S("err_bot_deactivated"),
        "CapacityBelowConfirmed" => S("err_capacity_below"),
        "GuideLimitReached" => S("err_guide_limit"),
        "NotFound" => S("err_not_found"),
        _ => S("api_error")
    };

    /// <summary>
    /// Proactive write-status probe: asks the backend what the write gates
    /// would do, BEFORE sending the admin's request. Fail-open (null) when
    /// the probe itself fails so a monitoring hiccup never blocks admins.
    /// </summary>
    private async Task<string?> GetWriteBlockAsync(long chatId, bool forCreate)
    {
        try
        {
            var status = await api.GetAsync<BotWriteStatusDto>(
                $"api/bots/me/write-status?forCreate={forCreate.ToString().ToLowerInvariant()}",
                actorTelegramId: chatId, isAdmin: true);
            return string.IsNullOrWhiteSpace(status?.BlockCode) ? null : status!.BlockCode;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Write-status probe failed (fail-open)");
            return null;
        }
    }

    // ---- Messages ---------------------------------------------------------------------

    private async Task HandleMessageAsync(Message message)
    {
        var chatId = message.Chat.Id;
        // Diagnostic: "chat not found" during menu-send is hard to chase remotely —
        // log exactly which chat/type the update came from (remove when resolved).
        logger.LogInformation(
            "Admin update: chatId={ChatId} chatType={ChatType} fromId={FromId}",
            chatId, message.Chat.Type, message.From?.Id);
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

            // The admin's own poster message stays: only the bot-to-bot
            // intermediate forward is deleted (backend removes its own carrier
            // right after capturing the file_id).

            // For edit mode: single combined PATCH + single menu return
            // (UpdateEventFieldAsync would send one menu per field).
            if (c.EditingEventIndex >= 0)
            {
                await ApplyPosterEditAsync(chatId, c);
                return;
            }

            await AskGuideCountAsync(chatId, c);
            return;
        }

        // Handle photo in edit poster mode
        if (c.Step == AdminStep.EditEvtPoster && message.Photo is { Length: > 0 })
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

            // The admin's own poster message stays: only the bot-to-bot
            // intermediate forward is deleted (backend removes its own carrier
            // right after capturing the file_id).

            // Single combined PATCH + single menu return (see above).
            await ApplyPosterEditAsync(chatId, c);
            return;
        }

        switch (c.Step)
        {
            case AdminStep.EditEvtName when text.Length > 0:
                await UpdateEventFieldAsync(chatId, c, "Name", text);
                break;

            case AdminStep.EditEvtDesc:
                await UpdateEventFieldAsync(chatId, c, "DescriptionText", text);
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
                }
                break;

            case AdminStep.EditEvtDate:
                await UpdateEventFieldAsync(chatId, c, "DateText", text);
                break;

case AdminStep.EditEvtTime:
                await UpdateEventFieldAsync(chatId, c, "TimeText", text);
                break;

            case AdminStep.EditEvtLocation:
                await UpdateEventFieldAsync(chatId, c, "LocationText", text);
                break;

            case AdminStep.EditEvtPoster:
                // Text means skip, photo handled above
                if (text is "رد" or "رد")
                {
                    await bot.SendMessage(chatId, "⏭️ پوستر بدون تغییر ماند.");
                }
                else
                {
                    await bot.SendMessage(chatId, "فقط عکس بفرستید یا «رد» برای رد شدن.");
                }
                break;

            case AdminStep.GuideAddTitle when text.Length > 0:
                c.DraftGuideTitle = text.Trim();
                c.Step = AdminStep.GuideAddContent;
                await bot.SendMessage(chatId, S("guide_add_content_prompt"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.GuideAddContent when text.Length > 0:
                {
                    var evId = c.EventCache[c.GuideEventIdx].Id;
                    await api.PostAsync<object>($"api/events/{evId}/guides",
                        new { Title = c.DraftGuideTitle, ContentText = text },
                        actorTelegramId: chatId, isAdmin: true);
                    c.DraftGuideTitle = string.Empty;
                    c.Step = AdminStep.None;
                    await bot.SendMessage(chatId, S("guide_added"));
                    await ShowGuidesAsync(chatId, c.GuideEventIdx);
                }
                break;

            case AdminStep.GuideEditTitle when text.Length > 0:
                {
                    var evId = c.EventCache[c.GuideEventIdx].Id;
                    var guideId = c.GuideCache[c.EditingGuideIndex].Id;
                    await api.PatchAsync<object>($"api/events/{evId}/guides/{guideId}",
                        new { Title = text.Trim() },
                        actorTelegramId: chatId, isAdmin: true);
                    c.Step = AdminStep.None;
                    await bot.SendMessage(chatId, S("guide_updated"));
                    await RefreshGuidesAsync(chatId, c);
                    await ShowGuideDetailAsync(chatId, c.EditingGuideIndex);
                }
                break;

            case AdminStep.GuideEditContent when text.Length > 0:
                {
                    var evId = c.EventCache[c.GuideEventIdx].Id;
                    var guideId = c.GuideCache[c.EditingGuideIndex].Id;
                    await api.PatchAsync<object>($"api/events/{evId}/guides/{guideId}",
                        new { ContentText = text },
                        actorTelegramId: chatId, isAdmin: true);
                    c.Step = AdminStep.None;
                    await bot.SendMessage(chatId, S("guide_updated"));
                    await RefreshGuidesAsync(chatId, c);
                    await ShowGuideDetailAsync(chatId, c.EditingGuideIndex);
                }
                break;

            // ---- Create-event wizard text steps (spec §11.1) ----
            case AdminStep.EvtName when text.Length > 0:
                c.DraftName = text.Trim();
                c.Step = AdminStep.EvtDesc;
                await bot.SendMessage(chatId, S("wizard_desc"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtDesc when text.Length > 0:
                c.DraftDesc = text;
                try
                {
                    c.DraftDescEntitiesJson = message.Entities is { Length: > 0 }
                        ? System.Text.Json.JsonSerializer.Serialize(message.Entities)
                        : null;
                }
                catch
                {
                    c.DraftDescEntitiesJson = null;
                }
                c.Step = AdminStep.EvtCapacity;
                await bot.SendMessage(chatId, S("wizard_capacity"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtCapacity:
                if (text.Trim() is "00" or "۰۰")
                {
                    c.DraftCapacity = null;
                }
                else if (int.TryParse(text.Trim(), out var wizCap) && wizCap > 0)
                {
                    c.DraftCapacity = wizCap;
                }
                else
                {
                    await bot.SendMessage(chatId, S("wizard_capacity_bad"), replyMarkup: CancelKeyboard());
                    return;
                }
                c.Step = AdminStep.EvtPrice;
                await bot.SendMessage(chatId, S("wizard_price"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtPrice:
                if (long.TryParse(text.Trim(), out var wizPrice) && wizPrice >= 0)
                {
                    c.DraftPrice = wizPrice;
                }
                else
                {
                    await bot.SendMessage(chatId, S("wizard_price_bad"), replyMarkup: CancelKeyboard());
                    return;
                }
                c.Step = AdminStep.EvtDate;
                await bot.SendMessage(chatId, S("wizard_date"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtDate when text.Length > 0:
                c.DraftDate = text.Trim();
                c.Step = AdminStep.EvtTime;
                await bot.SendMessage(chatId, S("wizard_time"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtTime when text.Length > 0:
                c.DraftTime = text.Trim();
                c.Step = AdminStep.EvtLocation;
                await bot.SendMessage(chatId, S("wizard_location"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtLocation when text.Length > 0:
                c.DraftLocation = text.Trim();
                c.Step = AdminStep.EvtPoster;
                await bot.SendMessage(chatId, S("wizard_poster"), replyMarkup: CancelKeyboard());
                break;

            case AdminStep.EvtPoster:
                // Text here means skip (photo is handled above); anything else re-prompts.
                if (text.Trim() is "رد")
                {
                    c.DraftPosterAdminFileId = null;
                    c.DraftPosterClientFileId = null;
                    await AskGuideCountAsync(chatId, c);
                }
                else
                {
                    await bot.SendMessage(chatId, S("wizard_poster"), replyMarkup: CancelKeyboard());
                }
                break;

            case AdminStep.EvtGuideCount:                if (!int.TryParse(text.Trim(), out var gc) || gc is < 0 or > 10)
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
        // Proactive status: warn BEFORE the admin attempts a blocked request.
        var block = await GetWriteBlockAsync(chatId, forCreate: false);
        var title = S("admin_panel_title") + (block is null ? string.Empty : "\n\n" + BlockCodeText(block));
        await bot.SendMessage(chatId, title,
            replyMarkup: new ReplyKeyboardMarkup([
                [S("new_event_btn")],
                [S("menu_events"), S("menu_overview")],
                [S("disc_title"), S("menu_payment_history")],
                [S("menu_payments")],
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
            case var t when t == S("menu_overview"):
                await ShowOverviewAsync(chatId);
                break;
            case var t when t == S("menu_payments"):
                await ShowPendingPaymentsAsync(chatId);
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

    /// <summary>Overview dashboard: tenant aggregates from GET api/statistics.</summary>
    private async Task ShowOverviewAsync(long chatId)
    {
        var stats = await api.GetAsync<RooyanEventHandler.Contracts.Statistics.StatisticsDto>(
            "api/statistics", actorTelegramId: chatId, isAdmin: true);
        if (stats is null)
        {
            await bot.SendMessage(chatId, S("api_error"));
            return;
        }

        await bot.SendMessage(chatId, S("overview_body",
            stats.TotalEvents,
            stats.TotalRegistrations,
            stats.AverageRegistrationsPerEvent,
            Ui.FormatPrice(stats.TotalIncomeRial),
            Ui.FormatPrice(stats.TotalRefundsRial),
            Ui.FormatPrice(stats.NetIncomeRial),
            stats.PublicDiscountUsage.TimesApplied,
            Ui.FormatPrice(stats.PublicDiscountUsage.TotalDiscountedRial),
            stats.PrivateDiscountUsage.TimesApplied,
            Ui.FormatPrice(stats.PrivateDiscountUsage.TotalDiscountedRial)));
    }

    /// <summary>Starts the create-event wizard with its first prompt (fixes the dead button).</summary>
    private async Task StartWizardAsync(long chatId)
    {
        // Proactive gate: refuse BEFORE the 9-step flow instead of failing at the end.
        var block = await GetWriteBlockAsync(chatId, forCreate: true);
        if (block is not null)
        {
            await bot.SendMessage(chatId, BlockCodeText(block));
            return;
        }

        var c = conversations.For(chatId);
        c.Step = AdminStep.EvtName;
        c.EditingEventIndex = -1;
        c.DraftName = string.Empty;
        c.DraftDesc = string.Empty;
        c.DraftDescEntitiesJson = null;
        c.DraftCapacity = null;
        c.DraftPrice = 0;
        c.DraftDate = string.Empty;
        c.DraftTime = string.Empty;
        c.DraftLocation = string.Empty;
        c.DraftPosterAdminFileId = null;
        c.DraftPosterClientFileId = null;
        c.GuideCount = 0;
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

        // Single-message UX: the clicked menu message is removed before the next
        // navigation message arrives. Plain system/confirmation texts are unaffected.
        // Best-effort: stale or already-deleted messages are ignored, and answering
        // the callback still works after the source message is deleted.
        if (callback.Message is not null)
        {
            try { await bot.DeleteMessage(chatId, callback.Message.MessageId); } catch { /* already gone */ }
        }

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

            case var d when d.StartsWith("evmembers:"):
                await bot.AnswerCallbackQuery(callback.Id, S("members_fetching"));
                await SendEventMembersAsync(chatId, int.Parse(d[10..]));
                break;

            case "sub:view":
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowSubscriptionAsync(chatId);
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

            case var d when d.StartsWith("partsback:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowEventManageAsync(chatId, int.Parse(d[10..]));
                break;

            case var d when d.StartsWith("evbcast:"):
                await bot.AnswerCallbackQuery(callback.Id);
                {
                    var idx = int.Parse(d[8..]);
                    await BeginBroadcastAsync(chatId, type: 1, c.EventCache[idx].Id);
                }
                break;

            case var d when d.StartsWith("ev_edit_menu:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowEditMenuAsync(chatId, int.Parse(d[13..]));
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

            case var d when d.StartsWith("evedit_date:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await StartEditDateAsync(chatId, c, int.Parse(d[12..]));
                break;

            case var d when d.StartsWith("evedit_time:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await StartEditTimeAsync(chatId, c, int.Parse(d[12..]));
                break;

            case var d when d.StartsWith("evedit_location:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await StartEditLocationAsync(chatId, c, int.Parse(d[16..]));
                break;

            case var d when d.StartsWith("evedit_poster:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await StartEditPosterAsync(chatId, c, int.Parse(d[14..]));
                break;

            case var d when d.StartsWith("evguides:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowGuidesAsync(chatId, int.Parse(d[9..]));
                break;

            case var d when d.StartsWith("evguidetitle:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await StartGuideEditTitleAsync(chatId, c, int.Parse(d[13..]));
                break;

            case var d when d.StartsWith("evguidecontent:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await StartGuideEditContentAsync(chatId, c, int.Parse(d[15..]));
                break;

            case var d when d.StartsWith("evguidedel_yes:"):
                await bot.AnswerCallbackQuery(callback.Id, S("done_toast"));
                {
                    var gi = int.Parse(d[15..]);
                    var evId = c.EventCache[c.GuideEventIdx].Id;
                    var guideId = c.GuideCache[gi].Id;
                    await api.DeleteAsync($"api/events/{evId}/guides/{guideId}",
                        actorTelegramId: chatId, isAdmin: true);
                    await bot.SendMessage(chatId, S("guide_deleted"));
                    await ShowGuidesAsync(chatId, c.GuideEventIdx);
                }
                break;

            case var d when d.StartsWith("evguidedel_no:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowGuideDetailAsync(chatId, int.Parse(d[14..]));
                break;

            case var d when d.StartsWith("evguidedel:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ConfirmDeleteGuideAsync(chatId, c, int.Parse(d[11..]));
                break;

            case var d when d.StartsWith("evguide:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowGuideDetailAsync(chatId, int.Parse(d[8..]));
                break;

            case "evguideadd":
                await bot.AnswerCallbackQuery(callback.Id);
                await StartGuideAddAsync(chatId, c);
                break;

            case "evguidesback":
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowGuidesAsync(chatId, c.GuideEventIdx);
                break;

            case "evguidesbacklist":
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowGuidesAsync(chatId, c.GuideEventIdx);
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

            case var d when d.StartsWith("edit_back_btn:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowEventManageAsync(chatId, int.Parse(d[14..]));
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
            {
                var parts = d.Split(':');
                await bot.AnswerCallbackQuery(callback.Id);
                await ToggleAdminAsync(chatId, c, Guid.Parse(parts[1]), parts[2] == "1");
                break;
            }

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
}