using RooyanEventHandler.Application.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Public;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Public;

/// <summary>Lists active contact methods shown in the bot's contact section (spec §5.2).</summary>
public sealed record ListContactMethodsQuery : IQuery<List<ContactMethodDto>>;

/// <summary>Returns active contact entries ordered for display; empty values are skipped.</summary>
public sealed class ListContactMethodsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListContactMethodsQuery, List<ContactMethodDto>>
{
    /// <inheritdoc />
    public async Task<List<ContactMethodDto>> Handle(ListContactMethodsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        return await db.ContactMethods
            .AsNoTracking()
            .Where(c => c.BotInstanceId == botId && c.IsActive && c.Value != string.Empty)
            .OrderBy(c => c.SortOrder)
            .Select(c => new ContactMethodDto(c.Id, c.Type, c.Value, c.DisplayLabel))
            .ToListAsync(ct);
    }
}

/// <summary>Lists active promoted Telegram channels (spec §5.2).</summary>
public sealed record ListChannelsQuery : IQuery<List<ChannelDto>>;

/// <summary>Returns active channels ordered for display.</summary>
public sealed class ListChannelsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListChannelsQuery, List<ChannelDto>>
{
    /// <inheritdoc />
    public async Task<List<ChannelDto>> Handle(ListChannelsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        return await db.Channels
            .AsNoTracking()
            .Where(ch => ch.BotInstanceId == botId && ch.IsActive)
            .OrderBy(ch => ch.SortOrder)
            .Select(ch => new ChannelDto(ch.Id, ch.Title, ch.TelegramUrl))
            .ToListAsync(ct);
    }
}

/// <summary>Tells the caller whether the acting Telegram user is an admin of this tenant.</summary>
public sealed record GetAdminMeQuery : IQuery<AdminMeDto>;

/// <summary>
/// Resolves the acting identity from the verified actor headers — the auth
/// handler already validated any BotAdmin claim against the database.
/// </summary>
public sealed class GetAdminMeHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<GetAdminMeQuery, global::RooyanEventHandler.Contracts.Admin.AdminMeDto>
{
    /// <inheritdoc />
    public Task<global::RooyanEventHandler.Contracts.Admin.AdminMeDto> Handle(GetAdminMeQuery request, CancellationToken ct)
    {
        var isAdmin = ctx.ActorType == Domain.Enums.ActorType.BotAdmin;
        var role = isAdmin ? "SuperAdmin" : "None";

        if (isAdmin && ctx.TelegramUserId is { } tg)
        {
            role = db.BotAdmins
                .Where(a => a.BotInstanceId == ctx.BotInstanceId &&
                            a.TelegramUserId == tg && a.IsActive)
                .OrderByDescending(a => a.Role)
                .Select(a => a.Role.ToString())
                .FirstOrDefault() ?? "Admin";
        }

        return Task.FromResult(new global::RooyanEventHandler.Contracts.Admin.AdminMeDto(isAdmin, role));
    }
}


