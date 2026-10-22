using Microsoft.Extensions.Logging;
using System.Text.RegularExpressions;
using RooyanEventHandler.Bot.ApiClient;
using RooyanEventHandler.Bot.State;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Contracts.Payments;
using RooyanEventHandler.Contracts.Public;
using RooyanEventHandler.Contracts.Registrations;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;

namespace RooyanEventHandler.Bot.UpdateHandlers;
using RooyanEventHandler.Bot.Resources;
using RooyanEventHandler.Domain.Enums;

/// <summary>
/// Central update dispatcher of the END-USER bot (spec §2.1 Bot layer, §10 UX rules,
/// §11.2 registration flow). Contains NO business rules — every decision comes from
/// the backend API. Admin features deliberately live in the separate admin-bot deployable.
/// </summary>
public sealed class UpdateDispatcher(
    ITelegramBotClient bot,
    BackendApi api,
    ConversationStore conversations,
    ILogger<UpdateDispatcher> logger)
{
    private const int PageSize = 6;

    /// <summary>Cancel keyboard shown during multi-step flows (spec §10).</summary>
    private static ReplyKeyboardMarkup CancelKeyboard() =>
        new([[S("cancel_keyboard")]]) { ResizeKeyboard = true };

    /// <summary>String lookup shortcut - all UI text lives in Resources/BotStrings.fa.json.</summary>
    private static string S(string key, params object[] args) => Resources.BotStrings.Get(key, args);
    private static readonly Regex DeepLink = new(@"^/start event_(?<token>[A-Za-z0-9_-]+)$");

    /// <summary>Entry point for every raw Telegram update.</summary>
    /// <param name="update">Raw update from polling or webhook.</param>
    public async Task HandleAsync(Update update)
    {
        try
        {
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
        catch (BackendApiException ex)
        {
            logger.LogWarning(ex, "Backend rejected an update");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception in HandleAsync");
        }
    }

    // ---- Messages -------------------------------------------------------------------

    private async Task HandleMessageAsync(Message message)
    {
        var chatId = message.Chat.Id;
        var text = message.Text ?? string.Empty;
        var c = conversations.For(chatId);

        if (text.StartsWith("/start"))
        {
            conversations.Clear(chatId);
            await OnStartAsync(chatId, text, message.From);
            return;
        }

        if (text is "/cancel" or "لغو ❌")
        {
            await CancelAsync(chatId, c);
            return;
        }

        // Receipt photos arrive while waiting on FlowStep.Receipt (spec §11.2 step 7).
        if (c.Step == FlowStep.Receipt && message.Photo is { Length: > 0 })
        {
            await SubmitReceiptAsync(message, c);
            return;
        }

        switch (c.Step)
        {
            case FlowStep.MainFirstName when text.Length > 0:
                c.Main = c.Main! with { FirstName = text };
                c.Step = FlowStep.MainLastName;
                await SendAsync(chatId, S("reg_step2"), CancelKeyboard());
                break;

            case FlowStep.MainLastName:
                c.Main = c.Main! with { LastName = text };
                c.Step = FlowStep.MainPhone;
                await SendAsync(chatId, S("reg_step3"), CancelKeyboard());
                break;

            case FlowStep.MainPhone:
                c.Main = c.Main! with { PhoneNumber = text };
                c.Step = FlowStep.CompanionsCount;
                await SendAsync(chatId, S("companions_prompt"), CancelKeyboard());
                break;

            case FlowStep.CompanionsCount:
                await CompanionCountAsync(chatId, c, text);
                break;

            case FlowStep.CompanionName when text.Length > 0:
            {
                c.CompanionDraftFirstName = text.Trim();
                c.Step = FlowStep.CompanionLastName;
                await SendAsync(chatId, S("companion_lastname", c.Companions.Count + 1), CancelKeyboard());
                break;
            }

            case FlowStep.CompanionLastName when text.Length > 0:
            {
                c.Companions.Add(new ParticipantInputDto(c.CompanionDraftFirstName, text.Trim(), string.Empty));
                c.CompanionDraftFirstName = string.Empty;
                c.Step = FlowStep.CompanionPhone;
                await SendAsync(chatId, S("companion_phone", c.Companions.Count), CancelKeyboard());
                break;
            }

            case FlowStep.CompanionPhone:
                var last = c.Companions[^1];
                c.Companions[^1] = new ParticipantInputDto(last.FirstName, last.LastName, text);
                if (c.Companions.Count < c.ExpectedCompanions)
                {
                    c.Step = FlowStep.CompanionName;
                    await SendAsync(chatId, S("companion_name", c.Companions.Count + 1), CancelKeyboard());
                }
                else
                {
                    await CalculateAsync(chatId, c);
                }
                break;

            case FlowStep.Discount:
                await ApplyDiscountAsync(chatId, c, text);
                break;

            default:
                await RouteMenuAsync(chatId, text);
                break;
        }
    }

    /// <summary>Persian reply-keyboard navigation (spec §10: high-level nav only).</summary>
    private async Task RouteMenuAsync(long chatId, string text)
    {
        switch (text)
        {
            case var t when t == S("menu_events"):
                await ShowEventListAsync(chatId, page: 1);
                break;

            case var t when t == S("menu_my_events"):
                await ShowMyEventsAsync(chatId);
                break;
            case var t when t == S("menu_contacts"):
                await ShowContactsAsync(chatId);
                break;

            case var t when t == S("menu_channels"):
                await ShowChannelsAsync(chatId);
                break;

            default:
                await ShowMainMenuAsync(chatId);
                break;
        }
    }

    /// <summary>Persistent high-level menu (spec §10 ReplyKeyboard rule).</summary>
    private async Task ShowMainMenuAsync(long chatId)
    {
        await bot.SendMessage(chatId, S("welcome"),
            replyMarkup: new ReplyKeyboardMarkup([
                [S("menu_events")],
                [S("menu_my_events")],
                [S("menu_contacts"), S("menu_channels")]
            ]) { ResizeKeyboard = true });
    }

    /// <summary>/start incl. deep links of the form /start event_&lt;token&gt; (spec §10).</summary>
    private async Task OnStartAsync(long chatId, string text, User? from)
    {
        // User upsert FIRST (spec §21) — every later API call needs the BotUser.
        await api.PostAsync<object>("api/users/start",
            new
            {
                TelegramUserId = from?.Id ?? chatId,
                FirstName = from?.FirstName,
                LastName = from?.LastName,
                Username = from?.Username
            },
            actorTelegramId: chatId);

        var match = DeepLink.Match(text);
        if (match.Success)
        {
            var events = await api.GetAsync<PagedResult<EventSummaryDto>>("api/events?pageSize=50");
            var target = events?.Items.FirstOrDefault(e => e.DeepLinkToken == match.Groups["token"].Value);
            if (target is null)
            {
                await bot.SendMessage(chatId, S("event_not_found"));
                await ShowMainMenuAsync(chatId);
                return;
            }

            // Check if event is available for registration (spec §11.2 step 1)
            if (!target.IsRegistrationOpen)
            {
                var reason = target.UnavailableReason switch
                {
                    "EventFull" => S("event_full"),
                    "EventCancelled" => S("event_cancelled"),
                    "EventCompleted" => S("event_completed"),
                    _ => $"⛔️ این رویداد قابل ثبت‌نام نیست: {Ui.ReasonText(target.UnavailableReason)}"
                };
                await bot.SendMessage(chatId, reason);
                await ShowMainMenuAsync(chatId);
                return;
            }

            await OpenEventDetailAsync(chatId, target.Id);
            return;
        }

        await ShowMainMenuAsync(chatId);
    }

    /// <summary>
    /// Explicit cancel semantics (spec §9.1/§10): clears conversation state and
    /// releases invoice/reservation server-side when one exists.
    /// </summary>
    private async Task CancelAsync(long chatId, Conversation c)
    {
        if (c.InvoiceId != Guid.Empty)
        {
            try
            {
                await api.PostAsync<object>($"api/invoices/{c.InvoiceId}/cancel", new { }, actorTelegramId: chatId);
            }
            catch (BackendApiException) { /* already terminal */ }
        }

        conversations.Clear(chatId);
        await bot.SendMessage(chatId, S("cancelled"), replyMarkup: new ReplyKeyboardRemove());
    }

    // ---- Events -----------------------------------------------------------------------

    /// <summary>Paginated active-event list with inline navigation (spec §10 pagination).</summary>
    private async Task ShowEventListAsync(long chatId, int page)
    {
        var events = await api.GetAsync<PagedResult<EventSummaryDto>>(
            $"api/events?status=Active&page={page}&pageSize={PageSize}");
        if (events is null || events.Items.Count == 0)
        {
            await bot.SendMessage(chatId, "فعلاً رویداد فعالی وجود ندارد.");
            return;
        }

        // Name-only buttons render wider (Telegram sizes by text); the date
        // lives on the detail screen instead (owner feedback).
        var rows = events.Items
            .Select(e => new[] { InlineKeyboardButton.WithCallbackData("🗓 " + e.Name, $"event:{e.Id}") })
            .ToList();

        var nav = new List<InlineKeyboardButton>();
        if (page > 1) nav.Add(InlineKeyboardButton.WithCallbackData("◀️ قبلی", $"evpage:{page - 1}"));
        if (page < events.TotalPages) nav.Add(InlineKeyboardButton.WithCallbackData("بعدی ▶️", $"evpage:{page + 1}"));
        if (nav.Count > 0) rows.Add(nav.ToArray());

        var c = conversations.For(chatId);
        c.EventsPage = page;

        await ReplaceMenuAsync(chatId, c, S("events_page", page, Math.Max(1, events.TotalPages)) + "\n" + S("events_header"),
            new InlineKeyboardMarkup(rows));
    }

    /// <summary>
    /// Event detail card. Full events hide Register and show the exact reason +
    /// Back button (spec §10); guide sections render beneath the card (spec §5.3).
    /// </summary>
    private async Task OpenEventDetailAsync(long chatId, Guid eventId)
    {
        var e = await api.GetAsync<EventDetailDto>($"api/events/{eventId}");
        if (e is null)
        {
            await bot.SendMessage(chatId, S("event_missing"));
            return;
        }

        conversations.For(chatId).OpenEvent = e;

        var capacity = e.IsUnlimitedCapacity ? S("capacity_unlimited") : $"{e.OccupiedCount}/{e.Capacity}";
        var status = e.IsRegistrationOpen ? S("open_registration") : $"🔴 {Ui.ReasonText(e.UnavailableReason)}";

        // Details message: title, description, date, time, location, price,
        // capacity, availability — in that order (owner requirement).
        var details = $"""
                       📅 {e.Name}

                       {e.DescriptionText}
                       ─────────────
                       🗓 {e.DateText} — ساعت {e.TimeText}
                       📍 {e.LocationText}
                       💵 {Ui.FormatPrice(e.PriceRial)} ریال
                       👥 ظرفیت: {capacity}
                       ─────────────
                       {status}
                       """;

        foreach (var g in e.Guides)
        {
            details += $"\n\n📖 {g.Title}\n{g.ContentText}";
        }

        InlineKeyboardMarkup markup = e.IsRegistrationOpen
            ? new([[InlineKeyboardButton.WithCallbackData(S("register_btn"), $"register:{e.Id}")]])
            : new([[InlineKeyboardButton.WithCallbackData(S("back_btn"), "back")]]);

        // Re-apply Telegram formatting captured at creation: entities were stored
        // relative to the description text — shift them by the caption prefix.
        List<Telegram.Bot.Types.MessageEntity>? entities = null;
        var prefix = $"📅 {e.Name}\n\n";
        if (!string.IsNullOrWhiteSpace(e.DescriptionEntitiesJson))
        {
            try
            {
                entities = System.Text.Json.JsonSerializer
                    .Deserialize<List<Telegram.Bot.Types.MessageEntity>>(e.DescriptionEntitiesJson)?
                    .Select(en => new Telegram.Bot.Types.MessageEntity
                    {
                        Type = en.Type,
                        Offset = en.Offset + prefix.Length,
                        Length = en.Length,
                        Url = en.Url,
                        Language = en.Language
                    })
                    .ToList();
            }
            catch (System.Text.Json.JsonException) { /* corrupt payload → plain text */ }
        }

        // Spec §10 + owner decision: PHOTO + full details as its CAPTION (one message).
        // Use PosterClientFileId (bot-specific file_id for this client bot).
        if (!string.IsNullOrWhiteSpace(e.PosterClientFileId))
        {
            var caption = prefix + details;
            try
            {
                if (caption.Length <= 1024)
                {
                    await bot.SendPhoto(chatId, e.PosterClientFileId,
                        caption: caption,
                        captionEntities: entities,
                        replyMarkup: markup);
                    return;
                }

                // Overflow fallback: photo alone, then the details as text.
                await bot.SendPhoto(chatId, e.PosterClientFileId);
                await bot.SendMessage(chatId, details, replyMarkup: markup, entities: entities);
                return;
            }
            catch (Telegram.Bot.Exceptions.ApiRequestException ex) when (ex.Message.Contains("wrong file identifier") || ex.Message.Contains("Bad Request"))
            {
                logger.LogWarning(ex, "Poster ClientFileId failed, fallback to text. Event {Id}", e.Id);
            }
        }

        await bot.SendMessage(chatId, details, replyMarkup: markup, entities: entities);
    }

    // ---- Registration flow (spec §11.2) --------------------------------------------------

    private async Task BeginRegistrationAsync(CallbackQuery callback)
    {
        var chatId = callback.Message!.Chat.Id;
        var c = conversations.For(chatId);
        c.Step = FlowStep.MainFirstName;
        c.EventId = Guid.Parse(callback.Data![9..]);
        c.Main = new ParticipantInputDto(string.Empty, string.Empty, string.Empty);

        await bot.AnswerCallbackQuery(callback.Id);
        await bot.SendMessage(chatId, S("reg_step1"), replyMarkup: CancelKeyboard());
    }

    private async Task CompanionCountAsync(long chatId, Conversation c, string text)
    {
        if (!int.TryParse(text.Trim(), out var count) || count is < 0 or > 9)
        {
            await bot.SendMessage(chatId, S("companions_bad"), replyMarkup: CancelKeyboard());
            return;
        }

        c.ExpectedCompanions = count;
        if (count == 0)
        {
            await CalculateAsync(chatId, c);
            return;
        }

        c.Step = FlowStep.CompanionName;
        await SendAsync(chatId, "همراه ۱ — نام و نام خانوادگی:", CancelKeyboard());
    }

    /// <summary>Calls the start endpoint then shows the confirmation summary.</summary>
    private async Task CalculateAsync(long chatId, Conversation c)
    {
        try
        {
            var result = await api.PostAsync<StartRegistrationResult>("api/registrations",
                new { EventId = c.EventId, MainParticipant = c.Main, Companions = c.Companions },
                actorTelegramId: chatId);

            if (result is null)
            {
                await bot.SendMessage(chatId, S("reg_failed"));
                conversations.Clear(chatId);
                return;
            }

            c.RegistrationId = result.RegistrationId;
            c.Step = FlowStep.Confirm;

            await bot.SendMessage(chatId,
                $"""
                 ✅ اطلاعات ثبت شد
                 👥 تعداد: {result.ParticipantCount} نفر
                 💵 مبلغ کل: {Ui.FormatPrice(result.OriginalAmount)} ریال

                 تأیید می‌کنید؟
                 """,
                replyMarkup: new InlineKeyboardMarkup([
                    [InlineKeyboardButton.WithCallbackData(S("confirm_btn"), "confirm"),
                     InlineKeyboardButton.WithCallbackData(S("cancel_btn"), "cancel-flow")]
                ]));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "CalculateAsync failed for chatId={ChatId}", chatId);
            var text = ex is BackendApiException apiEx ? RegistrationErrorText(apiEx) : S("reg_failed");
            await bot.SendMessage(chatId, text);
            conversations.Clear(chatId);
        }
    }

    /// <summary>Maps backend envelope codes to Persian user messages.</summary>
    private static string RegistrationErrorText(BackendApiException ex)
    {
        var code = Regex.Match(ex.Message, "\"Code\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
        return code switch
        {
            "PlanLimitExceeded" => S("err_plan_limit"),
            "RegistrationPostExpiryBlocked" => S("err_reg_after_expiry"),
            "SubscriptionExpired" or "BotDeactivated" => S("err_service_expired"),
            _ => S("reg_failed")
        };
    }

    private async Task ConfirmAsync(CallbackQuery callback)
    {
        var chatId = callback.Message!.Chat.Id;
        var c = conversations.For(chatId);

        await bot.AnswerCallbackQuery(callback.Id);

        // Apply discount first (if any), then confirm
        c.Step = FlowStep.Discount;

        var methods = await api.GetAsync<List<PaymentMethodDto>>("api/payments/methods") ?? [];
        var methodLines = methods.Count == 0
            ? ""
            : "\n" + string.Join("\n", methods.Select(m =>
                $"💳 {m.Title} — {m.BankName}\n🔢 {m.CardNumber}"));

        var keyboard = new InlineKeyboardMarkup([
            [InlineKeyboardButton.WithCallbackData("خیر", "disc-skip")]
        ]);

        await bot.SendMessage(chatId,
            $"👥 تعداد نفرات ثبت شد.{methodLines}\n\n🎟 کد تخفیف دارید؟ کد را بفرستید یا روی «خیر» کلیک کنید.",
            replyMarkup: keyboard);
    }

    private async Task ApplyDiscountAsync(long chatId, Conversation c, string code)
    {
        if (!string.Equals(code.Trim(), "خیر", StringComparison.Ordinal))
        {
            try
            {
                var applied = await api.PostAsync<ApplyDiscountResult>("api/registrations/discount",
                    new { RegistrationId = c.RegistrationId, Code = code }, actorTelegramId: chatId);
                if (applied is not null)
                {
                    await bot.SendMessage(chatId,
                        S("discount_applied", Ui.FormatPrice(applied.DiscountAmount), Ui.FormatPrice(applied.FinalAmount)));
                }
            }
            catch (BackendApiException ex) when (ex.Status == 422 || ex.Status == 404)
            {
                await bot.SendMessage(chatId, S("discount_invalid"));
                return; // stay on Discount step
            }
            catch (BackendApiException ex) when (ex.Status == 409)
            {
                // Registration already confirmed - discount can't be applied
                logger.LogWarning("Discount rejected (409) for RegistrationId={RegId}: {Msg}", c.RegistrationId, ex.Message);
            }
        }

        // Now confirm the registration (create invoice)
        var invoice = await api.PostAsync<InvoiceCreatedResult>("api/registrations/confirm",
            new { RegistrationId = c.RegistrationId }, actorTelegramId: chatId);

        if (invoice is null)
        {
            await bot.SendMessage(chatId, S("reg_failed"));
            conversations.Clear(chatId);
            return;
        }

        c.InvoiceId = invoice.InvoiceId;
        c.Step = FlowStep.Receipt;

        var methods = await api.GetAsync<List<PaymentMethodDto>>("api/payments/methods") ?? [];
        var methodLines = methods.Count == 0
            ? "\n💳 روش پرداختی ثبت نشده است."
            : "\n" + string.Join("\n", methods.Select(m =>
                $"💳 {m.Title} — {m.BankName}\n🔢 {m.CardNumber}"));

        await bot.SendMessage(chatId,
            $"🧾 فاکتور ساخته شد.\n💵 مبلغ: {Ui.FormatPrice(invoice.FinalAmount)} ریال\n⏰ مهلت: {invoice.ExpiresAt:HH:mm}\n{methodLines}\n\n💳 پس از واریز، تصویر رسید را ارسال کنید.",
            replyMarkup: new ReplyKeyboardRemove());
    }

    // ---- Receipts ------------------------------------------------------------------------------

    /// <summary>Album messages share MediaGroupId → backend merges into ONE submission batch (spec §5.5).</summary>
    private async Task SubmitReceiptAsync(Message message, Conversation c)
    {
        var photo = message.Photo!.OrderBy(p => p.FileSize).Last();

        byte[]? fileContent = null;
        try
        {
            var fileInfo = await bot.GetFile(photo.FileId);
            using var ms = new MemoryStream();
            await bot.DownloadFile(fileInfo, ms);
            fileContent = ms.ToArray();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to download receipt file {FileId}", photo.FileId);
        }

        try
        {
            await api.PostAsync<object>("api/payments/receipts",
                new
                {
                    RegistrationId = c.RegistrationId,
                    MediaGroupId = message.MediaGroupId,
                    Files = new[]
                    {
                        new { TelegramFileId = photo.FileId, MimeType = "image/jpeg", SizeBytes = photo.FileSize ?? 0L, FileContent = fileContent }
                    }
                },
                actorTelegramId: message.Chat.Id);
        }
        catch (BackendApiException ex)
        {
            // Never leave the user hanging: report, reset to main menu.
            logger.LogWarning(ex, "Receipt submission failed for RegistrationId={RegId}", c.RegistrationId);
            await bot.SendMessage(message.Chat.Id, "❌ ثبت رسید ناموفق بود. لطفاً دوباره تلاش کنید یا با پشتیبانی در تماس باشید.");
            await ShowMainMenuAsync(message.Chat.Id);
            conversations.Clear(message.Chat.Id);
            return;
        }

        // The user's own receipt message stays: only bot-to-bot intermediate
        // carriers are deleted (backend SendPhotoAsync removes its own forward
        // right after capturing the file_id). Deleting the human's original
        // would destroy their chat history with no benefit.
        await bot.SendMessage(message.Chat.Id, "✅ رسید دریافت شد؛ در انتظار بررسی ادمین.\nنتیجه از همین‌جا اعلام می‌شود.");

        // Return to main menu after receipt submission
        await ShowMainMenuAsync(message.Chat.Id);
        conversations.Clear(message.Chat.Id);
    }

    // ---- Contacts / channels ---------------------------------------------------------------------

    /// <summary>
    /// Contact section (spec §5.2): Persian labels per type, phone numbers in
    /// mono so users can tap-to-copy, empty values never shown.
    /// </summary>
    private async Task ShowContactsAsync(long chatId)
    {
        var contacts = await api.GetAsync<List<ContactMethodDto>>("api/public/contacts") ?? [];
        if (contacts.Count == 0)
        {
            await bot.SendMessage(chatId, S("contacts_none"));
            return;
        }

        var blocks = contacts.Select(c =>
        {
            // Mono formatting → tap-to-copy on mobile clients.
            var value = c.Type == ContactMethodType.Phone ? $"`{c.Value}`" : c.Value;

            var label = c.Type switch
            {
                ContactMethodType.Phone => S("contact_phone"),
                ContactMethodType.Instagram => S("contact_instagram"),
                ContactMethodType.Telegram => S("contact_telegram"),
                ContactMethodType.WhatsApp => S("contact_whatsapp"),
                ContactMethodType.Email => S("contact_email"),
                ContactMethodType.Website => S("contact_website"),
                _ => S("contact_other")
            };

            return $"{label}\n{value}";
        });

        await bot.SendMessage(chatId, S("contacts_title") + "\n\n" + string.Join("\n\n", blocks));
    }

    /// <summary>Promoted channels section.</summary>
    private async Task ShowChannelsAsync(long chatId)
    {
        var channels = await api.GetAsync<List<ChannelDto>>("api/public/channels") ?? [];
        if (channels.Count == 0)
        {
            await bot.SendMessage(chatId, S("channels_none"));
            return;
        }

        var rows = channels.Select(ch => new[]
            {
                InlineKeyboardButton.WithUrl(ch.Title, ch.TelegramUrl)
            })
            .ToArray();

        await bot.SendMessage(chatId, S("channels_title"), replyMarkup: new InlineKeyboardMarkup(rows));
    }

    // ---- Callbacks --------------------------------------------------------------------------------

    private async Task HandleCallbackAsync(CallbackQuery callback)
    {
        var data = callback.Data ?? string.Empty;
        var chatId = callback.Message?.Chat.Id ?? 0;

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
            case "back":
            case "list":
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowEventListAsync(chatId, conversations.For(chatId).EventsPage);
                break;

            case "home":
                await bot.AnswerCallbackQuery(callback.Id);
                conversations.Clear(chatId);
                await ShowMainMenuAsync(chatId);
                break;

            case "myevents":
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowMyEventsAsync(chatId);
                break;
            case var d when d.StartsWith("myevt:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowMyEventDetailAsync(chatId, Guid.Parse(d[6..]));
                break;
            case var d when d.StartsWith("evpage:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await ShowEventListAsync(chatId, int.Parse(d[7..]));
                break;

            case var d when d.StartsWith("event:"):
                await bot.AnswerCallbackQuery(callback.Id);
                await OpenEventDetailAsync(chatId, Guid.Parse(d[6..]));
                break;

            case var d when d.StartsWith("register:"):
                await BeginRegistrationAsync(callback);
                break;

            case "confirm":
                await ConfirmAsync(callback);
                break;

            case "disc-skip":
                await bot.AnswerCallbackQuery(callback.Id);
                {
                    var cSkip = conversations.For(chatId);
                    await ApplyDiscountAsync(chatId, cSkip, "خیر");
                }
                break;

            case "cancel-flow":
                await bot.AnswerCallbackQuery(callback.Id);
                await CancelAsync(chatId, conversations.For(chatId));
                break;
        }
    }

    // ---- Small helpers -----------------------------------------------------------------------------

    /// <summary>Sends a message and records its id for later cleanup (spec §10 anti-clutter).</summary>
    private async Task SendAsync(long chatId, string text, ReplyMarkup? replyMarkup = null) =>
        await bot.SendMessage(chatId, text, replyMarkup: replyMarkup);

    /// <summary>
    /// Deletes the previous inline menu before showing the next one
    /// (spec §10: delete previous menu message to prevent chat clutter).
    /// Best-effort: stale/deleted messages are ignored.
    /// </summary>
    private async Task ReplaceMenuAsync(long chatId, Conversation c, string text, InlineKeyboardMarkup markup)
    {
        if (c.LastMenuMessageId is { } oldId)
        {
            try { await bot.DeleteMessage(chatId, oldId); } catch { /* already gone */ }
        }

        var sent = await bot.SendMessage(chatId, text, replyMarkup: markup);
        c.LastMenuMessageId = sent.MessageId;
    }

    // ---- My events (attended) ------------------------------------------------------

    /// <summary>Events the user attended (confirmed registrations), newest first.</summary>
    private async Task ShowMyEventsAsync(long chatId)
    {
        var mine = await api.GetAsync<List<RooyanEventHandler.Contracts.Events.MyEventDto>>("api/events/mine",
            actorTelegramId: chatId) ?? [];

        if (mine.Count == 0)
        {
            await bot.SendMessage(chatId, S("my_events_none"));
            return;
        }

        var rows = mine.Select(m => new[]
        {
            InlineKeyboardButton.WithCallbackData(
                (m.Status == Domain.Enums.EventStatus.Cancelled ? "🔴 " : "✅ ") + m.Name,
                $"myevt:{m.EventId}")
        }).ToList();

        await bot.SendMessage(chatId, S("my_events_title"),
            replyMarkup: new InlineKeyboardMarkup(rows));
    }

    /// <summary>
    /// Attended-event card WITHOUT price/capacity (owner requirement) plus the
    /// WHO: leader + companion names of the user's own registration (spec §16).
    /// String heads straight for the latest requirement: buttons carry only the
    /// eventId (≤64 bytes) and the registration is re-resolved from the mine list.
    /// </summary>
    private async Task ShowMyEventDetailAsync(long chatId, Guid eventId)
    {
        var mine = await api.GetAsync<List<RooyanEventHandler.Contracts.Events.MyEventDto>>("api/events/mine",
            actorTelegramId: chatId) ?? [];
        var mineRow = mine.FirstOrDefault(m => m.EventId == eventId);
        if (mineRow is null)
        {
            await bot.SendMessage(chatId, S("event_missing"));
            return;
        }

        var e = await api.GetAsync<EventDetailDto>($"api/events/{eventId}");
        if (e is null)
        {
            await bot.SendMessage(chatId, S("event_missing"));
            return;
        }

        var participants = await api.GetAsync<List<RooyanEventHandler.Contracts.Registrations.RegistrationParticipantDto>>(
            $"api/registrations/{mineRow.RegistrationId}/participants", actorTelegramId: chatId) ?? [];
        var leader = participants.FirstOrDefault(p => p.IsMain);
        var companions = participants.Where(p => !p.IsMain)
            .Select(p => $"{p.FirstName} {p.LastName}".Trim())
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();

        var details = $"""
                       📅 {e.Name}
                       ─────────────
                       🗓 {e.DateText} — ساعت {e.TimeText}
                       📍 {e.LocationText}
                       ─────────────
                       {S("my_event_leader", ((leader?.FirstName ?? "") + " " + (leader?.LastName ?? "")).Trim())}
                       {S("my_event_companions", companions.Count == 0 ? S("my_event_no_companions") : string.Join(" ، ", companions))}
                       """;

        foreach (var g in e.Guides)
        {
            details += $"\n\n📖 {g.Title}\n{g.ContentText}";
        }

        await bot.SendMessage(chatId, details,
            replyMarkup: new InlineKeyboardMarkup([[
                InlineKeyboardButton.WithCallbackData(S("back_btn"), "myevents")]]));
    }
}