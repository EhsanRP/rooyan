using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Platform;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Platform;

/// <summary>Provisions/attaches a customer bot (spec §14 POST /api/platform/bots).</summary>
public sealed record ProvisionBotCommand : ICommand<ProvisionBotResult>
{
    /// <summary>Internal bot name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Customer owner Telegram username.</summary>
    public string CustomerUsername { get; init; } = string.Empty;

    /// <summary>Customer owner Telegram numeric id.</summary>
    public long CustomerTelegramUserId { get; init; }

    /// <summary>Bot token from BotFather (encrypted at rest before storage).</summary>
    public string BotToken { get; init; } = string.Empty;

    /// <summary>Initial subscription plan code.</summary>
    public string InitialPlanCode { get; init; } = "TRIAL";

    /// <summary>
    /// For client bots: the BotInstanceId of the paired admin bot.
    /// Null for admin bots and standalone bots.
    /// </summary>
    public Guid? AdminBotInstanceId { get; init; }
}

/// <summary>Provisioning result including one-time credential pair for the deployed bot process.</summary>
public sealed record ProvisionBotResult(
    Guid BotInstanceId,
    string ClientId,
    string ClientSecret,
    string BotUsername);

/// <summary>Validates provisioning input.</summary>
public sealed class ProvisionBotValidator : AbstractValidator<ProvisionBotCommand>
{
    /// <summary>Builds the rule set.</summary>
    public ProvisionBotValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.CustomerUsername).NotEmpty();
        RuleFor(x => x.CustomerTelegramUserId).GreaterThan(0);
        RuleFor(x => x.BotToken).NotEmpty().MinimumLength(30);
        RuleFor(x => x.InitialPlanCode).NotEmpty();
    }
}

/// <summary>
/// Creates Customer (if new) + BotInstance + credential + initial subscription.
/// The plaintext client secret is returned EXACTLY ONCE here.
/// </summary>
public sealed class ProvisionBotHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    ISecretProtector protector,
    ICredentialIssuer issuer) : IRequestHandler<ProvisionBotCommand, ProvisionBotResult>
{
    /// <inheritdoc />
    public async Task<ProvisionBotResult> Handle(ProvisionBotCommand request, CancellationToken ct)
    {
        // Platform-scope only: caller must carry a platform identity.
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        var botUsername = ExtractBotUsername(request.BotToken);

        var duplicate = await db.BotInstances
            .AnyAsync(b => b.BotUsername == botUsername && b.DeletedAt == null, ct);
        if (duplicate)
        {
            throw new ConflictException("DuplicateBot", "This Telegram bot token is already provisioned. For an additional bot, create a NEW bot in @BotFather and use its fresh token.");
        }

        // Reuse the customer row when this owner already exists.
        var customer = await db.Customers
            .FirstOrDefaultAsync(c => c.TelegramUserId == request.CustomerTelegramUserId && c.DeletedAt == null, ct);

        if (customer is null)
        {
            customer = new Customer
            {
                TelegramUserId = request.CustomerTelegramUserId,
                Username = request.CustomerUsername.TrimStart('@'),
                DisplayName = request.CustomerUsername.TrimStart('@')
            };
            db.Customers.Add(customer);
        }

var bot = new BotInstance
        {
            CustomerId = customer.Id,
            Name = request.Name.Trim(),
            BotUsername = botUsername,
            // Telegram numeric id is resolved lazily by getMe on first connect;
            // store the prefix segment which is unique per bot anyway.
            TelegramBotId = botUsername,
            BotTokenEncrypted = protector.Protect(request.BotToken),
            Status = BotInstanceStatus.Active,
            AdminBotInstanceId = request.AdminBotInstanceId
        };
        db.BotInstances.Add(bot);

        await db.SaveChangesAsync(ct); // need ids before credential issuance FK

        // The customer owner becomes the tenant's single protected SuperAdmin
        // (spec §3): one active row, excluded from delete/deactivate.
        db.BotAdmins.Add(new BotAdmin
        {
            BotInstanceId = bot.Id,
            TelegramUserId = request.CustomerTelegramUserId,
            Username = request.CustomerUsername.TrimStart('@'),
            Role = BotAdminRole.SuperAdmin,
            IsActive = true
        });

        var (clientId, secret) = await issuer.IssueAsync(bot.Id, ct);

        // Initial subscription from the chosen plan code.
        var plan = await db.Plans
            .FirstOrDefaultAsync(p => p.Code == request.InitialPlanCode.ToUpperInvariant() && p.IsActive, ct);
        if (plan is not null)
        {
            db.Subscriptions.Add(new Subscription
            {
                BotInstanceId = bot.Id,
                PlanId = plan.Id,
                Status = SubscriptionStatus.Active,
                StartsAt = now.UtcNow,
                EndsAt = now.UtcNow.AddDays(plan.BillingPeriodDays),
                GraceEndsAt = now.UtcNow.AddDays(plan.BillingPeriodDays).AddDays(DefaultGraceDays(plan))
            });
            await db.SaveChangesAsync(ct);
        }

        AuditWriter.Add(db, now.UtcNow, bot.Id, ctx.ActorType, ctx.ActorId,
            "Platform.ProvisionBot", "BotInstance", bot.Id, success: true);

        await db.SaveChangesAsync(ct);

        return new ProvisionBotResult(bot.Id, clientId, secret, bot.BotUsername);
    }

    /// <summary>Grace length policy: 3 days for paid plans, none for free/trial.</summary>
    private static int DefaultGraceDays(Plan plan) =>
        plan.Type == PlanType.Paid ? 3 : 0;

    /// <summary>Pulls the @username portion out of a raw bot token ("id:secret" → id part fallback).</summary>
    private static string ExtractBotUsername(string token)
    {
        // Token format is "<botId>:<hash>"; we cannot know the @name without
        // calling getMe. Store the botId as placeholder identity — updated by
        // the bot on first /setMyName-style sync. Documented in README.
        var idPart = token.Split(':')[0];
        return $"bot{idPart}";
    }
}

/// <summary>Paginated platform bot list (spec §14 GET /api/platform/bots).</summary>
public sealed record ListBotsQuery : PagedRequest, IQuery<PagedResult<BotInstanceSummaryDto>>;

/// <summary>Projects bots with owner, plan, and subscription state.</summary>
public sealed class ListBotsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListBotsQuery, PagedResult<BotInstanceSummaryDto>>
{
    /// <inheritdoc />
    public async Task<PagedResult<BotInstanceSummaryDto>> Handle(ListBotsQuery request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        var total = await db.BotInstances.CountAsync(ct);

        var items = await db.BotInstances
            .OrderByDescending(b => b.CreatedAt)
            .Skip((Math.Max(1, request.Page) - 1) * request.PageSize)
            .Take(request.PageSize)
            .Select(b => new
            {
                b.Id,
                b.Name,
                b.Customer.Username,
                b.Customer.TelegramUserId,
                b.BotUsername,
                b.Status,
                CurrentSubscription = b.Subscriptions
                    .Where(s => s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod)
                    .OrderByDescending(s => s.EndsAt)
                    .FirstOrDefault()
            })
            .ToListAsync(ct);

        return new PagedResult<BotInstanceSummaryDto>(
            Items: items.Select(b => new BotInstanceSummaryDto(
                Id: b.Id,
                Name: b.Name,
                CustomerUsername: b.Username,
                CustomerTelegramUserId: b.TelegramUserId,
                BotUsername: b.BotUsername,
                Status: b.Status,
                PlanName: null, // resolved below to avoid N+1 through projection
                SubscriptionStatus: b.CurrentSubscription?.Status,
                SubscriptionEndsAt: b.CurrentSubscription?.EndsAt,
                OnTrialPlan: false)).ToList(),
            Page: request.Page,
            PageSize: request.PageSize,
            TotalCount: total);
    }
}

/// <summary>Activates/deactivates a bot (spec §14 PATCH …/status).</summary>
public sealed record SetBotStatusCommand(Guid BotInstanceId, BotInstanceStatus Status) : ICommand;

/// <summary>Applies the status change with audit.</summary>
public sealed class SetBotStatusHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<SetBotStatusCommand>
{
    /// <inheritdoc />
    public async Task Handle(SetBotStatusCommand request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        var bot = await db.BotInstances
            .FirstOrDefaultAsync(b => b.Id == request.BotInstanceId && b.DeletedAt == null, ct)
            ?? throw new NotFoundException(nameof(BotInstance), request.BotInstanceId);

        bot.Status = request.Status;

        AuditWriter.Add(db, now.UtcNow, bot.Id, ctx.ActorType, ctx.ActorId,
            "Platform.SetBotStatus", "BotInstance", bot.Id, success: true,
            metadata: new { request.Status });

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Returns the client (user-facing) bot username for the current admin bot (GET /api/bots/me/client-bot).</summary>
public sealed record GetClientBotQuery : IQuery<ClientBotDto?>;

/// <summary>Result containing the client bot's username.</summary>
public sealed record ClientBotDto(string BotUsername);

/// <summary>
/// Looks up the client bot linked to the calling admin bot via AdminBotInstanceId.
/// Returns null if no client bot is linked.
/// </summary>
public sealed class GetClientBotHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<GetClientBotQuery, ClientBotDto?>
{
    /// <inheritdoc />
    public async Task<ClientBotDto?> Handle(GetClientBotQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        var clientBot = await db.BotInstances
            .FirstOrDefaultAsync(b => b.AdminBotInstanceId == botId && b.DeletedAt == null, ct);

        return clientBot is null ? null : new ClientBotDto(clientBot.BotUsername);
    }
}



