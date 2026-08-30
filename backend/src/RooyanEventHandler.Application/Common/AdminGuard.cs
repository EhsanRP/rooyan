using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Common;

/// <summary>
/// Authorization guard used by handlers: verifies the resolved caller context
/// is an active admin of the tenant. The API layer authenticates credentials;
/// this guard enforces per-operation admin rights server-side (spec §23).
/// </summary>
public static class AdminGuard
{
    /// <summary>
    /// Throws <see cref="ForbiddenException"/> unless the caller is an active
    /// BotAdmin (Admin or SuperAdmin) of the tenant.
    /// </summary>
    /// <param name="ctx">Caller identity.</param>
    public static void EnsureBotAdmin(ICurrentContext ctx)
    {
        if (ctx.ActorType is ActorType.BotAdmin or ActorType.PlatformOwner)
        {
            return;
        }

        throw new ForbiddenException("Bot admin privileges required.", new
        {
            ActorId = ctx.ActorId,
            ActorType = ctx.ActorType.ToString(),
            BotInstanceId = ctx.BotInstanceId
        });
    }
}
