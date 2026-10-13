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

// ─── Shared ───────────────────────────────────────────────────────────────

/// <summary>Proactive write-status probe for bots (pre-request prompts).</summary>
/// <param name="ForCreate">True when the upcoming operation creates an event (grace blocks it).</param>
public sealed record GetBotWriteStatusQuery(bool ForCreate) : IQuery<BotWriteStatusDto>, IAdminRequest;

/// <summary>Returns the code gates would throw, or null when allowed.</summary>
public sealed class GetBotWriteStatusHandler(
    ICurrentContext ctx,
    IFeatureLimitService features) : IRequestHandler<GetBotWriteStatusQuery, BotWriteStatusDto>
{
    /// <inheritdoc />
    public async Task<BotWriteStatusDto> Handle(GetBotWriteStatusQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);
        return new BotWriteStatusDto(await features.GetWriteBlockCodeAsync(botId, request.ForCreate, ct));
    }
}

/// <summary>Provisioning result including one-time credential pair for the deployed bot process.</summary>
public sealed record ProvisionBotResult(
    Guid BotInstanceId,
    string ClientId,
    string ClientSecret,
    string BotUsername);

// ─── Provision Admin Bot ──────────────────────────────────────────────────

/// <summary>Provision a new admin bot (POST /api/platform/bots/admin).</summary>
public sealed record ProvisionAdminBotCommand : ICommand<ProvisionBotResult>
{
    public string Name { get; init; } = string.Empty;
    public string CustomerUsername { get; init; } = string.Empty;
    public long CustomerTelegramUserId { get; init; }
    public string BotToken { get; init; } = string.Empty;
    public string BotUsername { get; init; } = string.Empty;
    public string InitialPlanCode { get; init; } = "TRIAL";
}

public sealed class ProvisionAdminBotValidator : AbstractValidator<ProvisionAdminBotCommand>
{
    public ProvisionAdminBotValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.CustomerUsername).NotEmpty();
        RuleFor(x => x.CustomerTelegramUserId).GreaterThan(0);
        RuleFor(x => x.BotToken).NotEmpty().MinimumLength(30);
        RuleFor(x => x.BotUsername).NotEmpty().MinimumLength(3);
        RuleFor(x => x.InitialPlanCode).NotEmpty();
    }
}

public sealed class ProvisionAdminBotHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    ISecretProtector protector,
    ICredentialIssuer issuer) : IRequestHandler<ProvisionAdminBotCommand, ProvisionBotResult>
{
    public async Task<ProvisionBotResult> Handle(ProvisionAdminBotCommand request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
            throw new ForbiddenException("Platform scope required.");

        var botUsername = request.BotUsername.Trim().TrimStart('@');

        if (await db.BotInstances.AnyAsync(b => b.BotUsername == botUsername && b.DeletedAt == null, ct))
            throw new ConflictException("DuplicateBot", $"Bot username '{botUsername}' is already provisioned.");

        var customer = await GetOrCreateCustomerAsync(request.CustomerUsername, request.CustomerTelegramUserId, ct);

        var bot = new BotInstance
        {
            CustomerId = customer.Id,
            Name = request.Name.Trim(),
            BotUsername = botUsername,
            TelegramBotId = botUsername,
            BotTokenEncrypted = protector.Protect(request.BotToken),
            Status = BotInstanceStatus.Active
        };
        db.BotInstances.Add(bot);
        await db.SaveChangesAsync(ct);

        db.BotAdmins.Add(new BotAdmin
        {
            BotInstanceId = bot.Id,
            TelegramUserId = request.CustomerTelegramUserId,
            Username = request.CustomerUsername.TrimStart('@'),
            Role = BotAdminRole.SuperAdmin,
            IsActive = true
        });

        var (clientId, secret) = await issuer.IssueAsync(bot.Id, ct);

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
        }

        AuditWriter.Add(db, now.UtcNow, bot.Id, ctx.ActorType, ctx.ActorId,
            "Platform.ProvisionAdminBot", "BotInstance", bot.Id, success: true);

        await db.SaveChangesAsync(ct);
        return new ProvisionBotResult(bot.Id, clientId, secret, bot.BotUsername);
    }

    private static int DefaultGraceDays(Plan plan) =>
        plan.Type == PlanType.Paid ? 3 : 0;

    private async Task<Customer> GetOrCreateCustomerAsync(string username, long telegramUserId, CancellationToken ct)
    {
        var customer = await db.Customers
            .FirstOrDefaultAsync(c => c.TelegramUserId == telegramUserId && c.DeletedAt == null, ct);
        if (customer is not null) return customer;

        customer = new Customer
        {
            TelegramUserId = telegramUserId,
            Username = username.TrimStart('@'),
            DisplayName = username.TrimStart('@')
        };
        db.Customers.Add(customer);
        return customer;
    }
}

// ─── Provision Client Bot ─────────────────────────────────────────────────

/// <summary>Provision a new client bot linked to an admin bot (POST /api/platform/bots/client).</summary>
public sealed record ProvisionClientBotCommand : ICommand<ProvisionBotResult>
{
    public string Name { get; init; } = string.Empty;
    public string CustomerUsername { get; init; } = string.Empty;
    public long CustomerTelegramUserId { get; init; }
    public string BotToken { get; init; } = string.Empty;
    public string BotUsername { get; init; } = string.Empty;
    public Guid AdminBotInstanceId { get; init; }
    public string InitialPlanCode { get; init; } = "TRIAL";
}

public sealed class ProvisionClientBotValidator : AbstractValidator<ProvisionClientBotCommand>
{
    public ProvisionClientBotValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.CustomerUsername).NotEmpty();
        RuleFor(x => x.CustomerTelegramUserId).GreaterThan(0);
        RuleFor(x => x.BotToken).NotEmpty().MinimumLength(30);
        RuleFor(x => x.BotUsername).NotEmpty().MinimumLength(3);
        RuleFor(x => x.AdminBotInstanceId).NotEmpty();
        RuleFor(x => x.InitialPlanCode).NotEmpty();
    }
}

public sealed class ProvisionClientBotHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    ISecretProtector protector,
    ICredentialIssuer issuer) : IRequestHandler<ProvisionClientBotCommand, ProvisionBotResult>
{
    public async Task<ProvisionBotResult> Handle(ProvisionClientBotCommand request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
            throw new ForbiddenException("Platform scope required.");

        var botUsername = request.BotUsername.Trim().TrimStart('@');

        if (await db.BotInstances.AnyAsync(b => b.BotUsername == botUsername && b.DeletedAt == null, ct))
            throw new ConflictException("DuplicateBot", $"Bot username '{botUsername}' is already provisioned.");

        var adminBot = await db.BotInstances
            .FirstOrDefaultAsync(b => b.Id == request.AdminBotInstanceId && b.DeletedAt == null, ct)
            ?? throw new NotFoundException(nameof(BotInstance), request.AdminBotInstanceId);

        var customer = await GetOrCreateCustomerAsync(request.CustomerUsername, request.CustomerTelegramUserId, ct);

        var bot = new BotInstance
        {
            CustomerId = customer.Id,
            Name = request.Name.Trim(),
            BotUsername = botUsername,
            TelegramBotId = botUsername,
            BotTokenEncrypted = protector.Protect(request.BotToken),
            Status = BotInstanceStatus.Active,
            AdminBotInstanceId = request.AdminBotInstanceId
        };
        db.BotInstances.Add(bot);
        await db.SaveChangesAsync(ct);

        var (clientId, secret) = await issuer.IssueAsync(bot.Id, ct);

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
        }

        AuditWriter.Add(db, now.UtcNow, bot.Id, ctx.ActorType, ctx.ActorId,
            "Platform.ProvisionClientBot", "BotInstance", bot.Id, success: true);

        await db.SaveChangesAsync(ct);
        return new ProvisionBotResult(bot.Id, clientId, secret, bot.BotUsername);
    }

    private static int DefaultGraceDays(Plan plan) =>
        plan.Type == PlanType.Paid ? 3 : 0;

    private async Task<Customer> GetOrCreateCustomerAsync(string username, long telegramUserId, CancellationToken ct)
    {
        var customer = await db.Customers
            .FirstOrDefaultAsync(c => c.TelegramUserId == telegramUserId && c.DeletedAt == null, ct);
        if (customer is not null) return customer;

        customer = new Customer
        {
            TelegramUserId = telegramUserId,
            Username = username.TrimStart('@'),
            DisplayName = username.TrimStart('@')
        };
        db.Customers.Add(customer);
        return customer;
    }
}

// ─── List Bots ────────────────────────────────────────────────────────────

/// <summary>Paginated platform bot list (spec §14 GET /api/platform/bots).</summary>
public sealed record ListBotsQuery : PagedRequest, IQuery<PagedResult<BotInstanceSummaryDto>>;

public sealed class ListBotsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListBotsQuery, PagedResult<BotInstanceSummaryDto>>
{
    public async Task<PagedResult<BotInstanceSummaryDto>> Handle(ListBotsQuery request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
            throw new ForbiddenException("Platform scope required.");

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
                PlanName: null,
                SubscriptionStatus: b.CurrentSubscription?.Status,
                SubscriptionEndsAt: b.CurrentSubscription?.EndsAt,
                OnTrialPlan: false)).ToList(),
            Page: request.Page,
            PageSize: request.PageSize,
            TotalCount: total);
    }
}

// ─── Set Bot Status ───────────────────────────────────────────────────────

/// <summary>Activates/deactivates a bot (spec §14 PATCH …/status).</summary>
public sealed record SetBotStatusCommand(Guid BotInstanceId, BotInstanceStatus Status) : ICommand;

public sealed class SetBotStatusHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<SetBotStatusCommand>
{
    public async Task Handle(SetBotStatusCommand request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
            throw new ForbiddenException("Platform scope required.");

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

// ─── Rotate Bot Token ─────────────────────────────────────────────────────

/// <summary>Replaces a bot's Telegram token (PATCH …/token). Needed after BotFather
/// revocation or when the stored token no longer matches the deployed bot.</summary>
public sealed record RotateBotTokenCommand(Guid BotInstanceId, string BotToken) : ICommand;

public sealed class RotateBotTokenValidator : AbstractValidator<RotateBotTokenCommand>
{
    public RotateBotTokenValidator()
    {
        RuleFor(x => x.BotInstanceId).NotEmpty();
        RuleFor(x => x.BotToken).NotEmpty().MinimumLength(30);
    }
}

public sealed class RotateBotTokenHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    ISecretProtector protector) : IRequestHandler<RotateBotTokenCommand>
{
    public async Task Handle(RotateBotTokenCommand request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
            throw new ForbiddenException("Platform scope required.");

        var bot = await db.BotInstances
            .FirstOrDefaultAsync(b => b.Id == request.BotInstanceId && b.DeletedAt == null, ct)
            ?? throw new NotFoundException(nameof(BotInstance), request.BotInstanceId);

        bot.BotTokenEncrypted = protector.Protect(request.BotToken.Trim());

        AuditWriter.Add(db, now.UtcNow, bot.Id, ctx.ActorType, ctx.ActorId,
            "Platform.RotateBotToken", "BotInstance", bot.Id, success: true);

        await db.SaveChangesAsync(ct);

        // NOTE: API and Worker cache Telegram clients per process AND the bot
        // process itself uses the token from its own appsettings — after rotation
        // restart api/worker AND update the deployed bot's appsettings if its
        // token changed as well.
    }
}

// ─── Get Client Bot ───────────────────────────────────────────────────────

/// <summary>Returns the client bot username for the current admin bot (GET /api/bots/me/client-bot).</summary>
public sealed record GetClientBotQuery : IQuery<ClientBotDto?>;

public sealed record ClientBotDto(string BotUsername);

public sealed class GetClientBotHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<GetClientBotQuery, ClientBotDto?>
{
    public async Task<ClientBotDto?> Handle(GetClientBotQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        var clientBot = await db.BotInstances
            .FirstOrDefaultAsync(b => b.AdminBotInstanceId == botId && b.DeletedAt == null, ct);

        return clientBot is null ? null : new ClientBotDto(clientBot.BotUsername);
    }
}
