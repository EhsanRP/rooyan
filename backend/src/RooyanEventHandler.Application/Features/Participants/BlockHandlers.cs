using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Admin;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Participants;

/// <summary>Admin-blocks a BotUser (spec §11.3 step 3). Independent of Telegram-level block.</summary>
public sealed record BlockBotUserCommand : ICommand, IAdminRequest
{
    /// <summary>User to block.</summary>
    public Guid BotUserId { get; init; }

    /// <summary>Reason stored with the block.</summary>
    public string Reason { get; init; } = string.Empty;
}

/// <summary>Unblocks a previously blocked user.</summary>
public sealed record UnblockBotUserCommand : ICommand, IAdminRequest
{
    /// <summary>User to unblock.</summary>
    public Guid BotUserId { get; init; }
}

/// <summary>Handles both directions of admin blocking with full history retention.</summary>
public sealed class BlockHandlers(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) :
    IRequestHandler<BlockBotUserCommand>,
    IRequestHandler<UnblockBotUserCommand>
{
    /// <inheritdoc />
    public async Task Handle(BlockBotUserCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);
        var adminId = Guid.Parse(ctx.ActorId!);

        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        var user = await db.BotUsers
            .FirstOrDefaultAsync(u => u.Id == request.BotUserId && clientBotIds.Contains(u.BotInstanceId), ct)
            ?? throw new NotFoundException(nameof(BotUser), request.BotUserId);

        // Idempotent: already blocked → no-op.
        if (user.IsAdminBlocked)
        {
            return;
        }

        user.IsAdminBlocked = true;
        db.BlockedUsers.Add(new BlockedUser
        {
            BotInstanceId = botId,
            BotUserId = user.Id,
            Reason = request.Reason,
            BlockedAt = now.UtcNow,
            BlockedByAdminId = adminId,
            IsActive = true
        });

        AuditWriter.Add(db, now.UtcNow, botId, ActorType.BotAdmin, ctx.ActorId,
            "Participant.Block", "BotUser", user.Id, success: true);

        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task Handle(UnblockBotUserCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);
        var adminId = Guid.Parse(ctx.ActorId!);

        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        var user = await db.BotUsers
            .FirstOrDefaultAsync(u => u.Id == request.BotUserId && clientBotIds.Contains(u.BotInstanceId), ct)
            ?? throw new NotFoundException(nameof(BotUser), request.BotUserId);

        var activeBlock = await db.BlockedUsers
            .FirstOrDefaultAsync(b => b.BotUserId == user.Id && b.IsActive && b.DeletedAt == null, ct);

        user.IsAdminBlocked = false;

        if (activeBlock is not null)
        {
            activeBlock.IsActive = false;
            activeBlock.UnblockedAt = now.UtcNow;
            activeBlock.UnblockedByAdminId = adminId;
        }

        AuditWriter.Add(db, now.UtcNow, botId, ActorType.BotAdmin, ctx.ActorId,
            "Participant.Unblock", "BotUser", user.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}
