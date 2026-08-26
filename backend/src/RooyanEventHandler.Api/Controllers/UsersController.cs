using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RooyanEventHandler.Application.Features.Users;

namespace RooyanEventHandler.Api.Controllers;

/// <summary>End-user lifecycle: /start upsert (spec §21).</summary>
[ApiController]
[Route("api/users")]
[Authorize(Policy = "BotScope")]
public sealed class UsersController(IMediator mediator) : ControllerBase
{
    /// <summary>
    /// Called by the bot on every /start. Creates or refreshes the BotUser,
    /// stamps LastStartedAt, clears Telegram-level blocks (admin blocks stay).
    /// </summary>
    /// <param name="command">Telegram identity from the update.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("start")]
    [ProducesResponseType(typeof(UserStartResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Start([FromBody] UserStartCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));
}
