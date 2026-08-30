using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RooyanEventHandler.Application.Features.Broadcasts;
using RooyanEventHandler.Application.Features.Discounts;
using RooyanEventHandler.Application.Features.Participants;
using RooyanEventHandler.Application.Features.Payments;
using RooyanEventHandler.Application.Features.Platform;
using RooyanEventHandler.Application.Features.Registrations;
using RooyanEventHandler.Application.Features.Settings;
using RooyanEventHandler.Application.Features.Statistics;
using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Public;
using RooyanEventHandler.Contracts.Registrations;
using RooyanEventHandler.Contracts.Settings;
using RooyanEventHandler.Contracts.Statistics;

namespace RooyanEventHandler.Api.Controllers;

/// <summary>Registration flow endpoints for customer bots (spec §9.1, §11.2).</summary>
[ApiController]
[Route("api/registrations")]
[Authorize(Policy = "BotScope")]
public sealed class RegistrationsController(IMediator mediator) : ControllerBase
{
    /// <summary>Starts a registration: validates capacity, dedupes persons, computes amounts.</summary>
    /// <param name="command">Participants + event.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost]
    [ProducesResponseType(typeof(StartRegistrationResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Start([FromBody] StartRegistrationCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Applies an optional discount code at the DiscountOptional step.</summary>
    /// <param name="command">Registration + code.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("discount")]
    [ProducesResponseType(typeof(ApplyDiscountResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> ApplyDiscount([FromBody] ApplyDiscountCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Confirms amounts and creates Invoice + Reservation (capacity reserved).</summary>
    /// <param name="command">Registration id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("confirm")]
    [ProducesResponseType(typeof(InvoiceCreatedResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Confirm([FromBody] ConfirmRegistrationCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Requests a participant-list edit (one pending per registration).</summary>
    /// <param name="command">New participant list.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("edit-request")]
    public async Task<IActionResult> RequestEdit([FromBody] RequestRegistrationEditCommand command, CancellationToken ct)
    {
        await mediator.Send(command, ct);
        return NoContent();
    }
}

/// <summary>Payment review endpoints for admins of the tenant bot.</summary>
[ApiController]
[Route("api/payments")]
[Authorize(Policy = "BotScope")]
public sealed class PaymentsController(IMediator mediator) : ControllerBase
{
    /// <summary>Submits one receipt batch (single photo or whole album).</summary>
    /// <param name="command">Files + media group id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("receipts")]
    [ProducesResponseType(typeof(SubmitReceiptResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> SubmitReceipt([FromBody] SubmitReceiptCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Receipts awaiting admin review (admin menu → payments).</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet("pending")]
    [ProducesResponseType(typeof(IReadOnlyList<PendingPaymentDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Pending(CancellationToken ct)
        => Ok(await mediator.Send(new RooyanEventHandler.Application.Features.Admin.ListPendingPaymentsQuery(), ct));

    /// <summary>Active receiving accounts shown to users at the payment step.</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet("methods")]
    public async Task<IActionResult> Methods(CancellationToken ct)
        => Ok(await mediator.Send(new RooyanEventHandler.Application.Features.Admin.ListActivePaymentMethodsQuery(), ct));

    /// <summary>Receipt file ids for one payment (rendered as photo/album by the admin bot).</summary>
    /// <param name="id">Payment id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpGet("{id:guid}/receipts")]
    public async Task<IActionResult> Receipts(Guid id, CancellationToken ct)
        => Ok(await mediator.Send(
            new RooyanEventHandler.Application.Features.Payments.ListPaymentReceiptsQuery(id), ct));

    /// <summary>Download receipt file content by payment id and file index.</summary>
    [HttpGet("{id:guid}/receipt-files/{fileIndex:int}")]
    public async Task<IActionResult> ReceiptFile(Guid id, int fileIndex, CancellationToken ct)
    {
        var result = await mediator.Send(new RooyanEventHandler.Application.Features.Payments.GetReceiptFileContentQuery(id, fileIndex), ct);
        if (result is null) return NotFound();
        return File(result.Value.Content, result.Value.MimeType, result.Value.FileName);
    }

    /// <summary>Payment history for an event participant (سوابق پرداخت).</summary>
    [HttpGet("history")]
    public async Task<IActionResult> History([FromQuery] Guid eventId, [FromQuery] Guid botUserId, CancellationToken ct)
        => Ok(await mediator.Send(new RooyanEventHandler.Application.Features.Payments.ListPaymentHistoryQuery { EventId = eventId, BotUserId = botUserId }, ct));

    /// <summary>Approves a payment — atomically confirms reservation and registration.</summary>
    /// <param name="id">Payment id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("{id:guid}/approve")]
    [ProducesResponseType(typeof(PaymentReviewResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Approve(Guid id, CancellationToken ct)
        => Ok(await mediator.Send(new ApprovePaymentCommand { PaymentId = id }, ct));

    /// <summary>Rejects a payment with a mandatory reason delivered to the user.</summary>
    /// <param name="id">Payment id.</param>
    /// <param name="command">Rejection payload.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("{id:guid}/reject")]
    [ProducesResponseType(typeof(PaymentReviewResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject(Guid id, [FromBody] RejectPaymentBody command, CancellationToken ct)
        => Ok(await mediator.Send(new RejectPaymentCommand { PaymentId = id, Reason = command.Reason }, ct));
}

/// <summary>Request body of the reject endpoint.</summary>
public sealed record RejectPaymentBody(string Reason);

/// <summary>Participant search and moderation (spec §11.3).</summary>
[ApiController]
[Route("api/participants")]
[Authorize(Policy = "BotScope")]
public sealed class ParticipantsController(IMediator mediator) : ControllerBase
{
    /// <summary>Server-side paginated search by name/phone (spec §10).</summary>
    /// <param name="term">Free-text filter.</param>
    /// <param name="eventId">Optional event filter.</param>
    /// <param name="page">1-based page.</param>
    /// <param name="pageSize">Page size.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpGet("search")]
    [ProducesResponseType(typeof(PagedResult<ParticipantSearchItemDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Search(
        [FromQuery] string? term, [FromQuery] Guid? eventId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => Ok(await mediator.Send(new SearchParticipantsQuery
        {
            Term = term,
            EventId = eventId,
            Page = page,
            PageSize = Math.Min(pageSize, 100)
        }, ct));

    /// <summary>Removes a confirmed participant with refund bookkeeping; frees capacity.</summary>
    /// <param name="command">Removal payload.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("remove")]
    public async Task<IActionResult> Remove([FromBody] RemoveParticipantCommand command, CancellationToken ct)
    {
        await mediator.Send(command, ct);
        return NoContent();
    }

    /// <summary>Admin-blocks a user (independent from Telegram block).</summary>
    /// <param name="command">Block payload.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("block")]
    public async Task<IActionResult> Block([FromBody] BlockBotUserCommand command, CancellationToken ct)
    {
        await mediator.Send(command, ct);
        return NoContent();
    }

    /// <summary>Unblocks a previously blocked user.</summary>
    /// <param name="command">Unblock payload.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("unblock")]
    public async Task<IActionResult> Unblock([FromBody] UnblockBotUserCommand command, CancellationToken ct)
    {
        await mediator.Send(command, ct);
        return NoContent();
    }
}

/// <summary>Edit-request review by admins (spec §9.2).</summary>
[ApiController]
[Route("api/registration-edit-requests")]
[Authorize(Policy = "BotScope")]
public sealed class RegistrationEditRequestsController(IMediator mediator) : ControllerBase
{
    /// <summary>Edit requests awaiting review (admin menu).</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet("pending")]
    [ProducesResponseType(typeof(IReadOnlyList<PendingEditRequestDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Pending(CancellationToken ct)
        => Ok(await mediator.Send(new RooyanEventHandler.Application.Features.Admin.ListPendingEditRequestsQuery(), ct));

    /// <summary>Approves an edit request — first valid approval wins.</summary>
    /// <param name="id">Edit request id.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("{id:guid}/approve")]
    public async Task<IActionResult> Approve(Guid id, CancellationToken ct)
    {
        await mediator.Send(new ApproveEditRequestCommand { EditRequestId = id }, ct);
        return NoContent();
    }

    /// <summary>Rejects an edit request with a mandatory reason.</summary>
    /// <param name="id">Edit request id.</param>
    /// <param name="body">Rejection payload.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, [FromBody] RejectEditBody body, CancellationToken ct)
    {
        await mediator.Send(new RejectEditRequestCommand { EditRequestId = id, Reason = body.Reason }, ct);
        return NoContent();
    }
}

/// <summary>Reject body for edit requests.</summary>
public sealed record RejectEditBody(string Reason);

/// <summary>Discount CRUD for admins (spec §13).</summary>
[ApiController]
[Route("api/discounts")]
[Authorize(Policy = "BotScope")]
public sealed class DiscountsController(IMediator mediator) : ControllerBase
{
    /// <summary>Creates a discount code.</summary>
    /// <param name="command">Discount payload.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost]
    [ProducesResponseType(typeof(DiscountDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Create([FromBody] CreateDiscountCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Creates a PERSONAL discount for one user (by Telegram id or @username).</summary>
    /// <param name="command">Target user + code payload.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("personal")]
    public async Task<IActionResult> CreatePersonal(
        [FromBody] RooyanEventHandler.Application.Features.Discounts.CreatePersonalDiscountCommand command,
        CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Lists all discounts of the tenant.</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(await mediator.Send(new ListDiscountsQuery(), ct));

    /// <summary>Disables a discount; existing invoices keep their snapshots.</summary>
    [HttpPost("{id:guid}/disable")]
    public async Task<IActionResult> Disable(Guid id, CancellationToken ct)
    {
        await mediator.Send(new DisableDiscountCommand(id), ct);
        return NoContent();
    }

    /// <summary>Hard-deletes a discount code.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await mediator.Send(new DeleteDiscountCommand(id), ct);
        return NoContent();
    }
}

/// <summary>Per-bot configurable settings (spec §8.2/§13).</summary>
[ApiController]
[Route("api/settings")]
[Authorize(Policy = "BotScope")]
public sealed class SettingsController(IMediator mediator) : ControllerBase
{
    /// <summary>Returns effective settings (defaults merged with overrides).</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet]
    [ProducesResponseType(typeof(BotSettingsDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct)
        => Ok(await mediator.Send(new GetSettingsQuery(), ct));

    /// <summary>Updates provided keys only.</summary>
    /// <param name="command">Changes.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPatch]
    public async Task<IActionResult> Update([FromBody] UpdateSettingsCommand command, CancellationToken ct)
    {
        await mediator.Send(command, ct);
        return NoContent();
    }
}

/// <summary>Broadcast preview/queue endpoints (spec §11.4–11.5).</summary>
[ApiController]
[Route("api/broadcasts")]
[Authorize(Policy = "BotScope")]
public sealed class BroadcastsController(IMediator mediator) : ControllerBase
{
    /// <summary>Previews a broadcast and returns the recipient count before queueing.</summary>
    /// <param name="command">Broadcast draft.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost("preview")]
    [ProducesResponseType(typeof(BroadcastPreviewResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Preview([FromBody] PreviewBroadcastCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Queues a broadcast for asynchronous rate-limited delivery.</summary>
    /// <param name="command">Confirmed broadcast.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost]
    [ProducesResponseType(typeof(BroadcastStatusDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Queue([FromBody] QueueBroadcastCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));
}

/// <summary>Tenant aggregate statistics (owner-confirmed scope, spec §27.9).</summary>
[ApiController]
[Route("api/statistics")]
[Authorize(Policy = "BotScope")]
public sealed class StatisticsController(IMediator mediator) : ControllerBase
{
    /// <summary>Returns income / registrations / averages / discount usage.</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet]
    [ProducesResponseType(typeof(StatisticsDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct)
        => Ok(await mediator.Send(new GetStatisticsQuery(), ct));
}

/// <summary>Identity probe used by the customer bot to reveal the admin menu.</summary>
[ApiController]
[Route("api/admin")]
[Authorize(Policy = "BotScope")]
public sealed class AdminController(IMediator mediator) : ControllerBase
{
    /// <summary>Reports whether the acting Telegram user is an active admin of this tenant.</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet("me")]
    [ProducesResponseType(typeof(AdminMeDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Me(CancellationToken ct)
        => Ok(await mediator.Send(new RooyanEventHandler.Application.Features.Public.GetAdminMeQuery(), ct));
}

/// <summary>User-facing read-only info: contact methods and promoted channels (spec §5.2).</summary>
[ApiController]
[Route("api/public")]
[Authorize(Policy = "BotScope")]
public sealed class PublicController(IMediator mediator) : ControllerBase
{
    /// <summary>Active contact entries for the contact section.</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet("contacts")]
    public async Task<IActionResult> Contacts(CancellationToken ct)
        => Ok(await mediator.Send(new RooyanEventHandler.Application.Features.Public.ListContactMethodsQuery(), ct));

    /// <summary>Active promoted channels.</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet("channels")]
    public async Task<IActionResult> Channels(CancellationToken ct)
        => Ok(await mediator.Send(new RooyanEventHandler.Application.Features.Public.ListChannelsQuery(), ct));
}

/// <summary>Bot info endpoints for tenant bots.</summary>
[ApiController]
[Route("api/bots")]
[Authorize(Policy = "BotScope")]
public sealed class BotInfoController(IMediator mediator) : ControllerBase
{
    /// <summary>Returns the paired client bot username for the calling admin bot.</summary>
    [HttpGet("me/client-bot")]
    [ProducesResponseType(typeof(ClientBotDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> GetClientBot(CancellationToken ct)
    {
        var result = await mediator.Send(new GetClientBotQuery(), ct);
        return result is null ? NoContent() : Ok(result);
    }
}



