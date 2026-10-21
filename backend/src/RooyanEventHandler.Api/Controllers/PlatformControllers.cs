using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RooyanEventHandler.Application.Features.Auth;
using RooyanEventHandler.Application.Features.Platform;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Platform;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Api.Controllers;

/// <summary>Platform admin authentication (spec §13).</summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController(IMediator mediator) : ControllerBase
{
    /// <summary>Logs a platform admin in and returns the JWT + refresh token.</summary>
    /// <param name="command">Credentials.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>Token pair.</returns>
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(LoginResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Login([FromBody] LoginCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));
}

/// <summary>Customer-bot provisioning and lifecycle (platform scope only).</summary>
[ApiController]
[Route("api/platform/bots")]
[Authorize(Policy = "PlatformScope")]
public sealed class PlatformBotsController(IMediator mediator) : ControllerBase
{
    /// <summary>Provisions a new admin bot.</summary>
    [HttpPost("admin")]
    [ProducesResponseType(typeof(ProvisionBotResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> ProvisionAdmin([FromBody] ProvisionAdminBotCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Provisions a new client bot linked to an admin bot.</summary>
    [HttpPost("client")]
    [ProducesResponseType(typeof(ProvisionBotResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> ProvisionClient([FromBody] ProvisionClientBotCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Paginated bot list with owner/plan/subscription info (spec §14).</summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<BotInstanceSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => Ok(await mediator.Send(new ListBotsQuery { Page = page, PageSize = Math.Min(pageSize, 100) }, ct));

    /// <summary>Activates or deactivates a bot.</summary>
    [HttpPatch("{id:guid}/status")]
    public async Task<IActionResult> SetStatus(Guid id, [FromBody] SetBotStatusRequest request, CancellationToken ct)
    {
        await mediator.Send(new SetBotStatusCommand(id, request.Status), ct);
        return NoContent();
    }

    /// <summary>Replaces a bot's Telegram token (BotFather revocation etc.).
    /// Restart api/worker afterwards — Telegram clients are cached per process.</summary>
    [HttpPatch("{id:guid}/token")]
    public async Task<IActionResult> RotateToken(Guid id, [FromBody] RotateBotTokenRequest request, CancellationToken ct)
    {
        await mediator.Send(new RotateBotTokenCommand(id, request.BotToken), ct);
        return NoContent();
    }

    /// <summary>Lists every customer group (admin + paired client bot) with the
    /// admin row's current subscription and period usage — owner-bot overview.</summary>
    [HttpGet("overview")]
    [ProducesResponseType(typeof(IReadOnlyList<BotGroupOverviewDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Overview(CancellationToken ct)
        => Ok(await mediator.Send(new GetBotGroupsOverviewQuery(), ct));
}

/// <summary>Plan management incl. feature switches/limits (platform scope only, spec §16–17).</summary>
[ApiController]
[Route("api/platform/plans")]
[Authorize(Policy = "PlatformScope")]
public sealed class PlansController(IMediator mediator) : ControllerBase
{
    /// <summary>Lists all plans with their feature switches/limits — verify seeded data here.</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<PlanWithFeaturesDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(await mediator.Send(new ListPlansWithFeaturesQuery(), ct));

    /// <summary>Creates a plan. Free/Trial plans are first-class like paid ones (owner decision).</summary>
    /// <param name="command">Plan payload.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost]
    [ProducesResponseType(typeof(PlanDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Create([FromBody] CreatePlanCommand command, CancellationToken ct)
        => Ok(await mediator.Send(command, ct));

    /// <summary>Edits price/period/name/active state.</summary>
    /// <param name="id">Plan id.</param>
    /// <param name="request">Changes.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpsertPlanRequest request, CancellationToken ct)
    {
        await mediator.Send(new UpdatePlanCommand
        {
            PlanId = id,
            Name = request.Name,
            PriceRial = request.PriceRial,
            BillingPeriodDays = request.BillingPeriodDays,
            IsActive = request.IsActive
        }, ct);
        return NoContent();
    }

    /// <summary>Sets one feature's enabled state / numeric limit — full owner control over every plan.</summary>
    /// <param name="id">Plan id.</param>
    /// <param name="key">Feature key (see FeatureKeys constants).</param>
    /// <param name="request">Feature state.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPatch("{id:guid}/features/{key}")]
    public async Task<IActionResult> SetFeature(Guid id, string key, [FromBody] SetPlanFeatureRequest request, CancellationToken ct)
    {
        await mediator.Send(new SetPlanFeatureCommand
        {
            PlanId = id,
            FeatureKey = key,
            IsEnabled = request.IsEnabled,
            LimitValue = request.LimitValue
        }, ct);
        return NoContent();
    }
}

/// <summary>Subscription creation/renewal (platform scope only).</summary>
[ApiController]
[Route("api/platform/subscriptions")]
[Authorize(Policy = "PlatformScope")]
public sealed class SubscriptionsController(IMediator mediator) : ControllerBase
{
    /// <summary>Lists recent subscriptions across all bots (max 200, newest first).</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<SubscriptionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(await mediator.Send(new ListSubscriptionsQuery(), ct));

    /// <summary>Creates/renews a subscription; history is retained per spec §18.</summary>
    /// <param name="request">Subscription payload.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost]
    [ProducesResponseType(typeof(SubscriptionDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Create([FromBody] UpsertSubscriptionRequest request, CancellationToken ct)
        => Ok(await mediator.Send(new CreateSubscriptionCommand
        {
            BotInstanceId = request.BotInstanceId,
            PlanCode = request.PlanCode,
            StartsAt = request.StartsAt
        }, ct));

    /// <summary>Applies signed quota adjustments (owner-bot increase/decrease).
    /// Extras never go below zero; days shift the subscription window.</summary>
    [HttpPatch("{botInstanceId:guid}/quota")]
    [ProducesResponseType(typeof(SubscriptionQuotaDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> AdjustQuota(Guid botInstanceId,
        [FromBody] AdjustSubscriptionQuotaRequest request, CancellationToken ct)
        => Ok(await mediator.Send(new AdjustSubscriptionQuotaCommand(
            botInstanceId, request.DaysDelta, request.EventsDelta, request.ParticipantsDelta), ct));
}


/// <summary>Platform-wide settings endpoints (owner scope only).</summary>
[ApiController]
[Route("api/platform/settings")]
[Authorize(Policy = "PlatformScope")]
public sealed class PlatformSettingsController(IMediator mediator) : ControllerBase
{
    /// <summary>Returns the registrations-after-expiry toggle value.</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet("registrations-after-expiry")]
    [ProducesResponseType(typeof(PlatformSettingDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRegistrationsAfterExpiry(CancellationToken ct)
        => Ok(new PlatformSettingDto(await mediator.Send(new GetRegistrationsAfterExpiryQuery(), ct)));

    /// <summary>Sets the registrations-after-expiry toggle ("allowed" | "blocked").</summary>
    /// <param name="request">New value.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPut("registrations-after-expiry")]
    public async Task<IActionResult> SetRegistrationsAfterExpiry(
        [FromBody] SetPlatformSettingRequest request, CancellationToken ct)
    {
        await mediator.Send(new SetRegistrationsAfterExpiryCommand(request.Value), ct);
        return NoContent();
    }
}

/// <summary>Platform admin account inspection (usernames only — never hashes).</summary>
[ApiController]
[Route("api/platform/admins")]
[Authorize(Policy = "PlatformScope")]
public sealed class PlatformAdminsController(IMediator mediator) : ControllerBase
{
    /// <summary>Lists platform admin accounts so seeded users can be verified.</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<PlatformAdminDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(await mediator.Send(new ListPlatformAdminsQuery(), ct));
}


/// <summary>Platform-owner identities that may use the Service Ownership Bot
/// (owner-bot settings → owner admins menu, spec §16).</summary>
[ApiController]
[Route("api/platform/owners")]
[Authorize(Policy = "PlatformScope")]
public sealed class PlatformOwnersController(IMediator mediator) : ControllerBase
{
    /// <summary>Lists every platform owner (active first) for the owner-bot menu.</summary>
    /// <param name="ct">Cancellation.</param>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<PlatformOwnerDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(await mediator.Send(new ListPlatformOwnersQuery(), ct));

    /// <summary>Creates an owner when missing or refreshes/re-activates an existing one.</summary>
    /// <param name="request">Owner profile.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPost]
    [ProducesResponseType(typeof(PlatformOwnerDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Upsert([FromBody] UpsertPlatformOwnerRequest request, CancellationToken ct)
        => Ok(await mediator.Send(new UpsertPlatformOwnerCommand
        {
            TelegramUserId = request.TelegramUserId,
            Username = request.Username,
            DisplayName = request.DisplayName
        }, ct));

    /// <summary>Activates/deactivates an owner; refuses the last active one.</summary>
    /// <param name="id">Owner row id.</param>
    /// <param name="request">Target state.</param>
    /// <param name="ct">Cancellation.</param>
    [HttpPatch("{id:guid}")]
    [ProducesResponseType(typeof(PlatformOwnerDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetActive(Guid id, [FromBody] SetPlatformOwnerRequest request, CancellationToken ct)
        => Ok(await mediator.Send(new SetPlatformOwnerActiveCommand(id, request.IsActive), ct));
}

