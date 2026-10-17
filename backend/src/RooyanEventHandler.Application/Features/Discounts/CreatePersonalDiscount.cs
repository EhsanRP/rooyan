using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Admin;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Discounts;

/// <summary>
/// Creates a PERSONAL discount targeted at one user identified by Telegram id
/// OR @username (owner requirement — a user may lack a username). Resolves the
/// BotUser inside the tenant, then delegates to the standard creation rules.
/// </summary>
public sealed record CreatePersonalDiscountCommand : ICommand<Guid>, IAdminRequest
{
    /// <summary>Target Telegram user id (used when Username is empty).</summary>
    public long? TelegramUserId { get; init; }

    /// <summary>Target @username (used when TelegramUserId is null/0).</summary>
    public string? Username { get; init; }

    /// <summary>Discount code text.</summary>
    public string Code { get; init; } = string.Empty;

    /// <summary>Percentage or fixed amount.</summary>
    public DiscountValueType DiscountType { get; init; }

    /// <summary>Percent 1–100 or Rial amount.</summary>
    public long Value { get; init; }
}

/// <summary>Validates the personal-discount payload.</summary>
public sealed class CreatePersonalDiscountValidator : AbstractValidator<CreatePersonalDiscountCommand>
{
    /// <summary>Builds the rule set.</summary>
    public CreatePersonalDiscountValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Value).GreaterThan(0);
        RuleFor(x => x.Value).InclusiveBetween(1, 100)
            .When(x => x.DiscountType == DiscountValueType.Percentage);
        RuleFor(x => x)
            .Must(x => (x.TelegramUserId is > 0) != !string.IsNullOrWhiteSpace(x.Username))
            .WithMessage("Provide exactly one of TelegramUserId or Username.");
    }
}

/// <summary>Resolves the target user, then creates the Private-scope discount.</summary>
public sealed class CreatePersonalDiscountHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    IFeatureLimitService features) : IRequestHandler<CreatePersonalDiscountCommand, Guid>
{
    /// <inheritdoc />
    public async Task<Guid> Handle(CreatePersonalDiscountCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        Common.AdminGuard.EnsureBotAdmin(ctx);

        var byTelegram = request.TelegramUserId is not null && request.TelegramUserId.Value > 0;
        var username = request.Username?.Trim().TrimStart('@');

        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        // Telegram usernames are case-insensitive: compare lowered on both sides.
        // Username may be null on old rows — guard before lowering (InMemory evaluates locally).
        var lowered = username?.ToLowerInvariant();
        var user = await db.BotUsers.FirstOrDefaultAsync(u =>
            clientBotIds.Contains(u.BotInstanceId) && u.DeletedAt == null &&
            (byTelegram
                ? u.TelegramUserId == request.TelegramUserId!.Value
                : u.Username != null && u.Username.ToLower() == lowered), ct);

        if (user is null)
        {
            throw new NotFoundException(nameof(BotUser),
                byTelegram ? request.TelegramUserId.ToString()! : username!);
        }

        var create = new CreateDiscountCommand
        {
            Code = request.Code,
            ScopeType = DiscountScopeType.Private,
            UserId = user.Id,
            Applicability = DiscountApplicabilityType.AllEvents,
            DiscountType = request.DiscountType,
            Value = request.Value
        };

        var dto = await new CreateDiscountHandler(db, ctx, now, features)
            .Handle(create, ct);

        return dto.Id;
    }
}
