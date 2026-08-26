using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RooyanEventHandler.Application.Features.Settings;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Api.Controllers;

/// <summary>
/// Admin CRUD for the bot's contact entries (spec §13 SettingsController:
/// "contact … policies"). Consumed by the admin bot's settings menu.
/// </summary>
[ApiController]
[Route("api/settings/contacts")]
[Authorize(Policy = "BotScope")]
public sealed class ContactMethodsController(IMediator mediator) : ControllerBase
{
    /// <summary>Lists every contact entry (active + inactive) for the admin view.</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(await mediator.Send(new ListAllContactMethodsQuery(), ct));

    /// <summary>Adds a contact entry.</summary>
    /// <param name="command">Entry payload.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateContactMethodCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Removes a contact entry.</summary>
    /// <param name="id">Entry id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await mediator.Send(new DeleteContactMethodCommand(id), ct);
        return NoContent();
    }
}

/// <summary>Admin CRUD for promoted channels (spec §13).</summary>
[ApiController]
[Route("api/settings/channels")]
[Authorize(Policy = "BotScope")]
public sealed class ChannelsController(IMediator mediator) : ControllerBase
{
    /// <summary>Lists every channel for the admin view.</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(await mediator.Send(new ListAllChannelsQuery(), ct));

    /// <summary>Adds a channel.</summary>
    /// <param name="command">Channel payload.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateChannelCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Removes a channel.</summary>
    /// <param name="id">Channel id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await mediator.Send(new DeleteChannelCommand(id), ct);
        return NoContent();
    }
}

/// <summary>Admin CRUD for receiving accounts (spec §13: "payment … policies").</summary>
[ApiController]
[Route("api/settings/payment-methods")]
[Authorize(Policy = "BotScope")]
public sealed class PaymentMethodsAdminController(IMediator mediator) : ControllerBase
{
    /// <summary>Lists every receiving account (including inactive) for the admin view.</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(await mediator.Send(new ListAllPaymentMethodsQuery(), ct));

    /// <summary>Adds a receiving account.</summary>
    /// <param name="command">Account payload.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreatePaymentMethodCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Removes a receiving account.</summary>
    /// <param name="id">Account id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await mediator.Send(new DeletePaymentMethodCommand(id), ct);
        return NoContent();
    }

    /// <summary>Makes this account the default receiving target.</summary>
    /// <param name="id">Account id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("{id:guid}/default")]
    public async Task<IActionResult> SetDefault(Guid id, CancellationToken ct)
    {
        await mediator.Send(new SetDefaultPaymentMethodCommand(id), ct);
        return NoContent();
    }
}

/// <summary>Tenant admin account management (spec §3/§5.2): add, edit, delete, list.</summary>
[ApiController]
[Route("api/settings/admins")]
[Authorize(Policy = "BotScope")]
public sealed class TenantAdminsController(IMediator mediator) : ControllerBase
{
    /// <summary>Lists this tenant's admin accounts (SuperAdmin first).</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(await mediator.Send(new RooyanEventHandler.Application.Features.Settings.ListTenantAdminsQuery(), ct));

    /// <summary>Adds a standard admin (MaxAdmins plan limit enforced).</summary>
    /// <param name="command">Telegram id + username.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost]
    public async Task<IActionResult> Add(
        [FromBody] RooyanEventHandler.Application.Features.Settings.AddTenantAdminCommand command,
        CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Edits username and/or active flag (SuperAdmin cannot be deactivated).</summary>
    /// <param name="id">Admin id.</param>
    /// <param name="command">Changes.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id,
        [FromBody] RooyanEventHandler.Application.Features.Settings.UpdateTenantAdminCommand command,
        CancellationToken ct)
    {
        await mediator.Send(command with { Id = id }, ct);
        return NoContent();
    }

    /// <summary>Deletes an admin (SuperAdmin protected).</summary>
    /// <param name="id">Admin id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await mediator.Send(new RooyanEventHandler.Application.Features.Settings.DeleteTenantAdminCommand(id), ct);
        return NoContent();
    }
}
