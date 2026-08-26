using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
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
public sealed class TenantTelegramSender(IAppDbContext db, ISecretProtector protector)
{
    private readonly ConcurrentDictionary<Guid, ITelegramBotClient> _clients = new();

    /// <summary>
    /// Sends one text message to a chat for the given tenant.
    /// </summary>
    /// <param name="botInstanceId">Tenant id.</param>
    /// <param name="telegramUserId">Target chat id.</param>
    /// <param name="text">Rendered message text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False only when Telegram reports a definitive user block.</returns>
    public async Task<bool> SendTextAsync(Guid botInstanceId, long telegramUserId, string text, CancellationToken cancellationToken)
    {
        var client = await GetClientAsync(botInstanceId, cancellationToken);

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
                return true;
            }
            catch (ApiRequestException ex) when (ex.ErrorCode == 403)
            {
                // User blocked the bot / chat inaccessible — definitive condition.
                return false;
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
            catch (Exception) when (attempt < 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, ++attempt)), cancellationToken);
            }
        }
    }

    /// <summary>Gets (or builds and caches) the Telegram client of a tenant.</summary>
    private async ValueTask<ITelegramBotClient> GetClientAsync(Guid botInstanceId, CancellationToken ct)
    {
        if (_clients.TryGetValue(botInstanceId, out var cached))
        {
            return cached;
        }

        var encrypted = await db.BotInstances
            .Where(b => b.Id == botInstanceId)
            .Select(b => b.BotTokenEncrypted)
            .FirstAsync(ct);

        var client = new TelegramBotClient(protector.Unprotect(encrypted));
        _clients[botInstanceId] = client;
        return client;
    }
}
