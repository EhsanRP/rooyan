using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Contracts.Events;

/// <summary>Uploads photo bytes to client bot via TenantTelegramSender and returns client bot's file_id.</summary>
public sealed record UploadPhotoForClientBotCommand(byte[] PhotoBytes, long AdminChatId) : ICommand<UploadPhotoForClientBotResponse>;

/// <summary>Response containing client bot's file_id.</summary>
public sealed record UploadPhotoForClientBotResponse(string FileId);

/// <summary>
/// Handles uploading photo to client bot.
/// The admin bot sends bytes; we forward to the paired client bot via ITelegramFileSender.
/// </summary>
public sealed class UploadPhotoForClientBotHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    ITelegramFileSender telegramSender) : IRequestHandler<UploadPhotoForClientBotCommand, UploadPhotoForClientBotResponse>
{
    public async Task<UploadPhotoForClientBotResponse> Handle(UploadPhotoForClientBotCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        // Get the paired client bot instance
        var clientBot = await db.BotInstances
            .FirstOrDefaultAsync(b => b.AdminBotInstanceId == botId && b.DeletedAt == null, ct)
            ?? throw new NotFoundException("ClientBot", "No paired client bot found");

        // Send photo to client bot (the chatId is the admin's chat id where client bot will send the photo)
        var fileId = await telegramSender.SendPhotoAsync(
            clientBot.Id,
            request.PhotoBytes,
            request.AdminChatId,
            ct);

        if (string.IsNullOrEmpty(fileId))
        {
            throw new BusinessRuleException("PhotoUploadFailed", "Failed to upload photo to client bot");
        }

        return new UploadPhotoForClientBotResponse(fileId);
    }
}