using RooyanEventHandler.Contracts.Admin;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RooyanEventHandler.Application.Features.Events;
using RooyanEventHandler.Application.Features.Invoices;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Events;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Api.Security;
using System.Security.Claims;

namespace RooyanEventHandler.Api.Controllers;

/// <summary>Event management for customer bots (spec §13–14).</summary>
[ApiController]
[Route("api/events")]
[Authorize(Policy = "BotScope")]
public sealed class EventsController(IMediator mediator) : ControllerBase
{
    /// <summary>Paginated event list (optionally filtered by status).</summary>
    /// <param name="status">Optional status filter.</param>
    /// <param name="page">1-based page.</param>
    /// <param name="pageSize">Page size (max 100).</param>
    /// <param name="ct">Cancellation.</param>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<EventSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        [FromQuery] Domain.Enums.EventStatus? status,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => Ok(await mediator.Send(new ListEventsQuery { Status = status, Page = page, PageSize = Math.Min(pageSize, 100) }, ct));

    /// <summary>Event detail incl. registration availability reason.</summary>
    /// <param name="id">Event id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(EventDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        => Ok(await mediator.Send(new GetEventQuery(id), ct));

    /// <summary>Events the ACTING user attended (confirmed) — for the client bot's "my events".</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet("mine")]
    public async Task<IActionResult> Mine(CancellationToken ct)
        => Ok(await mediator.Send(new RooyanEventHandler.Application.Features.Events.ListMyEventsQuery(), ct));

    /// <summary>Creates an event and returns its deep-link token (spec §11.1).</summary>
    /// <param name="command">Event payload.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost]
    [ProducesResponseType(typeof(CreateEventResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Create([FromBody] CreateEventCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Edits mutable fields; capacity cannot drop below confirmed participants.</summary>
    /// <param name="id">Event id.</param>
    /// <param name="command">Changes.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateEventCommand command, CancellationToken ct)
    {
        await mediator.Send(command with { EventId = id }, ct);
        return NoContent();
    }

    /// <summary>Paginated participant list for this event (spec §11.3/§14).</summary>
    /// <param name="id">Event id.</param>
    /// <param name="page">1-based page.</param>
    /// <param name="pageSize">Page size (max 100).</param>
    /// <param name="ct">Cancellation.</param>
    [HttpGet("{id:guid}/participants")]
    [ProducesResponseType(typeof(PagedResult<EventParticipantDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Participants(Guid id, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => Ok(await mediator.Send(new RooyanEventHandler.Application.Features.Admin.ListEventParticipantsQuery
        {
            EventId = id,
            Page = page,
            PageSize = Math.Min(pageSize, 100)
        }, ct));

    /// <summary>Marks the event completed.</summary>
    /// <param name="id">Event id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("{id:guid}/complete")]
    public async Task<IActionResult> Complete(Guid id, CancellationToken ct)
    {
        await mediator.Send(new CompleteEventCommand(id), ct);
        return NoContent();
    }

    /// <summary>Cancels the event and notifies confirmed participants.</summary>
    /// <param name="id">Event id.</param>
    /// <param name="body">Optional reason delivered to users.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, [FromBody] CancelEventBody body, CancellationToken ct)
    {
        await mediator.Send(new CancelEventCommand(id) { Reason = body?.Reason }, ct);
        return NoContent();
    }

    /// <summary>Silent soft-delete: hides the event WITHOUT notifying users (unlike cancel).</summary>
    /// <param name="id">Event id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await mediator.Send(new DeleteEventCommand(id), ct);
        return NoContent();
    }

    /// <summary>Adds one guide section at the end of the event's guide list (max 10).</summary>
    /// <param name="id">Event id.</param>
    /// <param name="body">Title + body.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("{id:guid}/guides")]
    [ProducesResponseType(typeof(GuideSectionViewDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddGuide(Guid id, [FromBody] AddGuideBody body, CancellationToken ct)
        => Ok(await mediator.Send(new AddEventGuideCommand
        {
            EventId = id, Title = body.Title, ContentText = body.ContentText
        }, ct));

    /// <summary>Edits a guide section's title and/or body.</summary>
    /// <param name="id">Event id.</param>
    /// <param name="guideId">Section id.</param>
    /// <param name="body">New values (null = unchanged).</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPatch("{id:guid}/guides/{guideId:guid}")]
    public async Task<IActionResult> UpdateGuide(Guid id, Guid guideId, [FromBody] UpdateGuideBody body, CancellationToken ct)
    {
        await mediator.Send(new UpdateEventGuideCommand
        {
            EventId = id, GuideId = guideId, Title = body.Title, ContentText = body.ContentText
        }, ct);
        return NoContent();
    }

    /// <summary>Soft-deletes a guide section (hidden from users, kept for history).</summary>
    /// <param name="id">Event id.</param>
    /// <param name="guideId">Section id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpDelete("{id:guid}/guides/{guideId:guid}")]
    public async Task<IActionResult> DeleteGuide(Guid id, Guid guideId, CancellationToken ct)
    {
        await mediator.Send(new DeleteEventGuideCommand(id, guideId), ct);
        return NoContent();
    }

    /// <summary>Uploads photo for client bot — admin bot sends bytes, backend forwards to client bot, returns client's file_id.</summary>
    [HttpPost("upload-photo-for-client-bot")]
    [ProducesResponseType(typeof(UploadPhotoForClientBotResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> UploadPhotoForClientBot(CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await Request.Body.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();

        // Get the admin's chat id from the actor claim
        var adminChatId = long.TryParse(User.FindFirstValue(BotCredentialClaims.TelegramUserId), out var id) ? id : 0;

        var result = await mediator.Send(new UploadPhotoForClientBotCommand(bytes, adminChatId), ct);
        return Ok(result);
    }
}

/// <summary>Invoice operations for customer bots.</summary>
[ApiController]
[Route("api/invoices")]
[Authorize(Policy = "BotScope")]
public sealed class InvoicesController(IMediator mediator) : ControllerBase
{
    /// <summary>Cancels an invoice and releases its capacity reservation (spec §8.1/§9.1).</summary>
    /// <param name="id">Invoice id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        await mediator.Send(new CancelInvoiceCommand { InvoiceId = id }, ct);
        return NoContent();
    }
}




/// <summary>Request body of the cancel-event endpoint.</summary>
public sealed record CancelEventBody(string? Reason);

/// <summary>Request body for adding a guide section.</summary>
public sealed record AddGuideBody(string Title, string ContentText);

/// <summary>Request body for editing a guide section (null = unchanged).</summary>
public sealed record UpdateGuideBody(string? Title, string? ContentText);

