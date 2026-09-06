using RooyanEventHandler.Application.Abstractions;

namespace RooyanEventHandler.Application.Abstractions;

/// <summary>
/// Outcome of one outbound Telegram send, so callers can tell a dead chat
/// apart from a broken bot configuration (spec §20–21 diagnostics).
/// </summary>
public enum TelegramSendOutcome
{
    /// <summary>Telegram accepted the message.</summary>
    Sent,

    /// <summary>Definitive per-chat failure (HTTP 400/403: blocked, chat not
    /// found, bot never started). Retrying will not help this chat.</summary>
    NotReachable,

    /// <summary>Our side is broken (HTTP 401: token invalid/revoked).
    /// Fix via PATCH /api/platform/bots/{id}/token, then restart api+worker.
    /// Must NEVER be treated as "user blocked the bot".</summary>
    ConfigurationError
}

/// <summary>
/// Abstraction for sending files to Telegram bots.
/// </summary>
public interface ITelegramFileSender
{
    /// <summary>
    /// Sends a photo to a chat and returns the file_id.
    /// </summary>
    /// <param name="botInstanceId">Target bot instance id.</param>
    /// <param name="photoBytes">Photo bytes.</param>
    /// <param name="chatId">Chat id to send to.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Telegram file_id or null on failure.</returns>
    Task<string?> SendPhotoAsync(Guid botInstanceId, byte[] photoBytes, long chatId, CancellationToken cancellationToken);
}