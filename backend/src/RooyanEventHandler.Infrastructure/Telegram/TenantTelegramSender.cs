using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Abstractions;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace RooyanEventHandler.Infrastructure.Telegram;

/// <summary>
/// Worker-facing outbound sender (spec §20–21):
/// - Resolves the tenant's decrypted bot token into a cached ITelegramBotClient.
/// - Bounded retry (3 attempts, exponential backoff) honoring 429 responses.
/// - Definitive block (HTTP 403 from Telegram) is reported to callers, who flip
///   BotUser.IsTelegramBlocked.
/// Never performs unbounded synchronous loops — one message per call.
/// </summary>
public sealed class TenantTelegramSender(
    IAppDbContext db,
    ISecretProtector protector,
    ILogger<TenantTelegramSender> logger) : ITelegramFileSender
{
    private readonly ConcurrentDictionary<Guid, (ITelegramBotClient Client, string BotUsername)> _clients = new();

    /// <summary>
    /// Sends one text message to a chat for the given tenant.
    /// </summary>
    /// <param name="botInstanceId">Tenant id.</param>
    /// <param name="telegramUserId">Target chat id.</param>
    /// <param name="text">Rendered message text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>What happened; transient errors still throw after retries.</returns>
    public async Task<TelegramSendOutcome> SendTextAsync(Guid botInstanceId, long telegramUserId, string text, CancellationToken cancellationToken)
    {
        var (client, botName) = await GetClientAsync(botInstanceId, cancellationToken);

        var attempt = 0;
        while (true)
        {
            try
            {
                await client.SendMessage(
                    telegramUserId,
                    text,
                    parseMode: ParseMode.Html,
                    cancellationToken: cancellationToken);
                return TelegramSendOutcome.Sent;
            }
            catch (ApiRequestException ex) when (ex.ErrorCode is 400 or 403)
            {
                // Definitive per-chat failure — no retry (each retry just burns
                // seconds) and no throw (one dead recipient must not poison the
                // whole batch). Logged with full context for diagnostics.
                logger.LogWarning(ex,
                    "Telegram sendText FAILED via bot {BotName} ({BotId}) to chat {ChatId}: {Reason}",
                    botName, botInstanceId, telegramUserId, DescribeFailure(ex));
                return TelegramSendOutcome.NotReachable;
            }
            catch (ApiRequestException ex) when (ex.ErrorCode == 401)
            {
                // OUR token is invalid/revoked — every recipient of this bot
                // fails the same way. Fail fast (don't block the queue behind
                // endless retries) and NEVER flag users as blocked for this.
                logger.LogError(
                    "Telegram sendText CONFIG ERROR via bot {BotName} ({BotId}) to chat {ChatId}: {Reason}. " +
                    "Rotate the token via PATCH /api/platform/bots/{BotId}/token, then restart api+worker.",
                    botName, botInstanceId, telegramUserId, DescribeFailure(ex), botInstanceId);
                return TelegramSendOutcome.ConfigurationError;
            }
            catch (ApiRequestException ex) when (ex.ErrorCode == 429 && attempt < 3)
            {
                // Rate limited: back off (respect RetryAfter when provided).
                var wait = ex.Parameters.RetryAfter is { } seconds
                    ? TimeSpan.FromSeconds(seconds + 1)
                    : TimeSpan.FromSeconds(Math.Pow(2, ++attempt));
                await Task.Delay(wait, cancellationToken);
                attempt++;
            }
            catch (Exception ex) when (attempt < 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, ++attempt)), cancellationToken);
            }
            catch (Exception ex)
            {
                // Retries exhausted — log full context, then throw so the
                // worker retries this batch later instead of marking Failed.
                logger.LogError(ex,
                    "Telegram sendText GIVING UP (transient) via bot {BotName} ({BotId}) to chat {ChatId} after {Attempts} attempts",
                    botName, botInstanceId, telegramUserId, attempt + 1);
                throw;
            }
        }
    }

    /// <summary>
    /// Sends a photo to a chat for the given tenant and returns the file_id.
    /// </summary>
    /// <param name="botInstanceId">Tenant id (client bot).</param>
    /// <param name="photoBytes">Photo bytes.</param>
    /// <param name="chatId">Chat id to send the photo to (where the photo will be uploaded).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Telegram file_id of the uploaded photo, or null on failure.</returns>
    /// <remarks>
    /// File-id transfer policy: the sent message is only an intermediate carrier
    /// for obtaining the bot-specific file_id, so it is deleted right after the
    /// file_id is captured (best-effort). Human-authored originals live in the
    /// bots' own chats and are never touched here.
    /// </remarks>
    public async Task<string?> SendPhotoAsync(Guid botInstanceId, byte[] photoBytes, long chatId, CancellationToken cancellationToken)
    {
        var (client, botName) = await GetClientAsync(botInstanceId, cancellationToken);

        var attempt = 0;
        while (true)
        {
            try
            {
                using var ms = new MemoryStream(photoBytes);
                var message = await client.SendPhoto(
                    chatId: chatId,
                    photo: InputFile.FromStream(ms, "photo.jpg"),
                    cancellationToken: cancellationToken);
                var fileId = message.Photo?.LastOrDefault()?.FileId;

                // Intermediate carrier — remove it now that file_id is captured.
                try { await client.DeleteMessage(chatId, message.MessageId, cancellationToken); }
                catch { /* already gone / no rights — file_id is what matters */ }

                return fileId;
            }
            catch (ApiRequestException ex) when (ex.ErrorCode is 400 or 403)
            {
                logger.LogWarning(ex,
                    "Telegram sendPhoto FAILED via bot {BotName} ({BotId}) to chat {ChatId}: {Reason}",
                    botName, botInstanceId, chatId, DescribeFailure(ex));
                return null;
            }
            catch (ApiRequestException ex) when (ex.ErrorCode == 401)
            {
                logger.LogError(
                    "Telegram sendPhoto CONFIG ERROR via bot {BotName} ({BotId}) to chat {ChatId}: {Reason}. " +
                    "Rotate the token via PATCH /api/platform/bots/{BotId}/token, then restart api+worker.",
                    botName, botInstanceId, chatId, DescribeFailure(ex), botInstanceId);
                return null;
            }
            catch (ApiRequestException ex) when (ex.ErrorCode == 429 && attempt < 3)
            {
                var wait = ex.Parameters.RetryAfter is { } seconds
                    ? TimeSpan.FromSeconds(seconds + 1)
                    : TimeSpan.FromSeconds(Math.Pow(2, ++attempt));
                await Task.Delay(wait, cancellationToken);
                attempt++;
            }
            catch (Exception) when (attempt < 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, ++attempt)), cancellationToken);
            }
        }
    }

    /// <summary>Gets (or builds and caches) the Telegram client of a tenant.</summary>
    private async ValueTask<(ITelegramBotClient Client, string BotUsername)> GetClientAsync(Guid botInstanceId, CancellationToken ct)
    {
        if (_clients.TryGetValue(botInstanceId, out var cached))
        {
            return cached;
        }

        var row = await db.BotInstances
            .Where(b => b.Id == botInstanceId)
            .Select(b => new { b.BotTokenEncrypted, b.BotUsername })
            .FirstAsync(ct);

        var client = new TelegramBotClient(protector.Unprotect(row.BotTokenEncrypted));
        var entry = (Client: (ITelegramBotClient)client, BotUsername: row.BotUsername);
        _clients[botInstanceId] = entry;
        return entry;
    }

    /// <summary>
    /// Turns a Telegram API error into a human-readable reason with a fix hint,
    /// so worker logs alone explain every delivery failure.
    /// </summary>
    private static string DescribeFailure(ApiRequestException ex)
    {
        var hint = ex.ErrorCode switch
        {
            400 when ex.Message.Contains("chat not found", StringComparison.OrdinalIgnoreCase) =>
                " — chat not found: this user never started THIS bot (wrong bot token? check the sending bot id)",
            400 => " — bad request (empty text? wrong chat id?)",
            403 when ex.Message.Contains("blocked", StringComparison.OrdinalIgnoreCase) =>
                " — user blocked the bot (/start will unblock)",
            403 => " — forbidden (kicked/blocked, or bot lacks rights)",
            401 => " — bot token invalid or revoked (BotFather)",
            429 => " — rate limited by Telegram",
            _ => string.Empty
        };
        return $"HTTP {ex.ErrorCode}: {ex.Message}{hint}";
    }
}
