using RooyanEventHandler.Application.Abstractions;

namespace RooyanEventHandler.Application.Abstractions;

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