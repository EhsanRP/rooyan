using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Entities;

namespace RooyanEventHandler.Application.Features.Users;

/// <summary>
/// /start upsert for end users (spec §21): creates the BotUser on first contact,
/// stamps LastStartedAt (eligibility signal for broadcasts), and clears the
/// Telegram-level block flag — admin blocks are NEVER cleared here.
/// </summary>
public sealed record UserStartCommand : ICommand<UserStartResult>
{
    /// <summary>Telegram user id (from the authenticated actor header).</summary>
    public long TelegramUserId { get; init; }

    /// <summary>Telegram profile first name (may be empty).</summary>
    public string? FirstName { get; init; }

    /// <summary>Telegram profile last name (may be empty).</summary>
    public string? LastName { get; init; }

    /// <summary>Telegram @username (may be empty).</summary>
    public string? Username { get; init; }
}

/// <summary>Whether this was a brand-new registration.</summary>
public sealed record UserStartResult(Guid BotUserId, bool Created);

/// <summary>Idempotent upsert keyed on (BotInstanceId, TelegramUserId) — spec §5.2 uniqueness.</summary>
public sealed class UserStartHandler(IAppDbContext db, ICurrentContext ctx, IDateTime now)
    : IRequestHandler<UserStartCommand, UserStartResult>
{
    /// <inheritdoc />
    public async Task<UserStartResult> Handle(UserStartCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new Common.ForbiddenException("Bot credential required.");

        var user = await db.BotUsers
            .FirstOrDefaultAsync(u => u.BotInstanceId == botId && u.TelegramUserId == request.TelegramUserId, ct);

        var created = false;

        if (user is null)
        {
            user = new BotUser
            {
                BotInstanceId = botId,
                TelegramUserId = request.TelegramUserId,
                FirstName = request.FirstName,
                LastName = request.LastName,
                Username = request.Username,
                LastStartedAt = now.UtcNow
            };
            db.BotUsers.Add(user);
            created = true;
        }
        else
        {
            // Profile fields refresh (Telegram names are mutable).
            user.FirstName = request.FirstName ?? user.FirstName;
            user.LastName = request.LastName ?? user.LastName;
            user.Username = request.Username ?? user.Username;
            user.LastStartedAt = now.UtcNow;

            // Spec §21: definitive Telegram blocks reset when the user returns.
            user.IsTelegramBlocked = false;
        }

        await db.SaveChangesAsync(ct);
        return new UserStartResult(user.Id, created);
    }
}
