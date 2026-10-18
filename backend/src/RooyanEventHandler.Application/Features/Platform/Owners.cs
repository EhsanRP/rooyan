using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Contracts.Platform;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Platform;

/// <summary>Lists every platform-owner identity that may use the Service Ownership Bot.</summary>
public sealed record ListPlatformOwnersQuery : IQuery<List<PlatformOwnerDto>>;

/// <summary>Returns all PlatformOwner rows, new active-first.</summary>
public sealed class ListPlatformOwnersHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListPlatformOwnersQuery, List<PlatformOwnerDto>>
{
    /// <inheritdoc />
    public async Task<List<PlatformOwnerDto>> Handle(ListPlatformOwnersQuery request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        return await db.PlatformOwners
            .OrderByDescending(o => o.IsActive)
            .ThenBy(o => o.CreatedAt)
            .Select(o => new PlatformOwnerDto(o.Id, o.TelegramUserId, o.Username, o.DisplayName, o.IsActive))
            .ToListAsync(ct);
    }
}

/// <summary>Creates a platform owner when missing; refreshes + re-activates when present.</summary>
public sealed record UpsertPlatformOwnerCommand : ICommand<PlatformOwnerDto>
{
    /// <summary>Telegram user id of the owner.</summary>
    public long TelegramUserId { get; init; }

    /// <summary>Telegram @username (informational).</summary>
    public string Username { get; init; } = string.Empty;

    /// <summary>Display name for owner-bot menus.</summary>
    public string DisplayName { get; init; } = string.Empty;
}

/// <summary>Upserts a PlatformOwner row for the owner-bot access menu.</summary>
public sealed class UpsertPlatformOwnerHandler(IAppDbContext db, ICurrentContext ctx, IDateTime now)
    : IRequestHandler<UpsertPlatformOwnerCommand, PlatformOwnerDto>
{
    /// <inheritdoc />
    public async Task<PlatformOwnerDto> Handle(UpsertPlatformOwnerCommand request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        if (request.TelegramUserId <= 0)
        {
            throw new BusinessRuleException("OwnerTelegramIdInvalid", "شناسه تلگرام باید یک عدد مثبت معتبر باشد.");
        }

        var owner = await db.PlatformOwners
            .FirstOrDefaultAsync(o => o.TelegramUserId == request.TelegramUserId, ct);

        if (owner is null)
        {
            owner = new PlatformOwner
            {
                TelegramUserId = request.TelegramUserId,
                Username = request.Username.Trim().TrimStart('@').Trim(),
                DisplayName = request.DisplayName.Trim(),
                IsActive = true
            };
            db.PlatformOwners.Add(owner);
        }
        else
        {
            owner.Username = request.Username.Trim().TrimStart('@').Trim();
            owner.DisplayName = request.DisplayName.Trim();
            owner.IsActive = true; // re-adding a profile always clears a stale deactivation
        }

        AuditWriter.Add(db, now.UtcNow, owner.Id, ctx.ActorType, ctx.ActorId,
            "Platform.UpsertOwner", "PlatformOwner", owner.Id, success: true);

        await db.SaveChangesAsync(ct);

        return new PlatformOwnerDto(owner.Id, owner.TelegramUserId, owner.Username, owner.DisplayName, owner.IsActive);
    }
}

/// <summary>Activates or deactivates one platform owner via the owner-bot menu.</summary>
public sealed record SetPlatformOwnerActiveCommand(Guid OwnerId, bool IsActive) : ICommand<PlatformOwnerDto>;

/// <summary>Refuses to deactivate the LAST active owner — that would lock every
/// admin out of the Service Ownership Bot's own menu system.</summary>
public sealed class SetPlatformOwnerActiveHandler(IAppDbContext db, ICurrentContext ctx, IDateTime now)
    : IRequestHandler<SetPlatformOwnerActiveCommand, PlatformOwnerDto>
{
    /// <inheritdoc />
    public async Task<PlatformOwnerDto> Handle(SetPlatformOwnerActiveCommand request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        var owner = await db.PlatformOwners.FirstOrDefaultAsync(o => o.Id == request.OwnerId, ct)
                    ?? throw new NotFoundException(nameof(PlatformOwner), request.OwnerId);

        if (!request.IsActive)
        {
            var activeCount = await db.PlatformOwners.CountAsync(o => o.IsActive, ct);
            if (activeCount <= 1 && owner.IsActive)
            {
                throw new BusinessRuleException(
                    "OwnerLastActive",
                    "آخرین ادمینِ فعال قابل غیرفعال‌سازی نیست.");
            }
        }

        owner.IsActive = request.IsActive;

        AuditWriter.Add(db, now.UtcNow, owner.Id, ctx.ActorType, ctx.ActorId,
            request.IsActive ? "Platform.OwnerActivated" : "Platform.OwnerDeactivated",
            "PlatformOwner", owner.Id, success: true);

        await db.SaveChangesAsync(ct);

        return new PlatformOwnerDto(owner.Id, owner.TelegramUserId, owner.Username, owner.DisplayName, owner.IsActive);
    }
}
