using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Contracts.Registrations;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Domain.Rules;

namespace RooyanEventHandler.Application.Features.Registrations;

/// <summary>Applies an optional discount at the DiscountOptional step (spec §11.2 step 4).</summary>
public sealed record ApplyDiscountCommand : ICommand<ApplyDiscountResult>
{
    /// <summary>Registration being priced.</summary>
    public Guid RegistrationId { get; init; }

    /// <summary>Discount code as typed by the user (case-insensitive).</summary>
    public string Code { get; init; } = string.Empty;
}

/// <summary>
/// Validates the code against DiscountRules and stores the result on the
/// registration. Invoice snapshots are created later — this only pre-prices.
/// </summary>
public sealed class ApplyDiscountHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<ApplyDiscountCommand, ApplyDiscountResult>
{
    /// <inheritdoc />
    public async Task<ApplyDiscountResult> Handle(ApplyDiscountCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        var user = await db.BotUsers
            .FirstOrDefaultAsync(u => u.TelegramUserId == ctx.TelegramUserId && u.BotInstanceId == botId, ct)
            ?? throw new ForbiddenException("Unknown user for this bot.");

        var registration = await db.Registrations
            .FirstOrDefaultAsync(r => r.Id == request.RegistrationId && r.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(Registration), request.RegistrationId);

        if (registration.Status is not (RegistrationStatus.CollectCompanions or RegistrationStatus.Calculated or RegistrationStatus.DiscountOptional))
        {
            throw new ConflictException("InvalidState", "Discount can only be applied before invoice creation.");
        }

        if (registration.BotUserId != user.Id)
        {
            throw new ForbiddenException("Registration belongs to another user.");
        }

        var code = request.Code.Trim().ToUpperInvariant();
        string? reason = null;

        // Resolve the effective BotInstanceId for client bots (discounts stored under admin bot).
        var effectiveBotId = await ResolveEventBotIdAsync(botId, ct);

        var discount = await db.Discounts
            .FirstOrDefaultAsync(d => d.BotInstanceId == effectiveBotId && d.DeletedAt == null &&
                                      d.Code.ToUpper() == code, ct);

        if (discount is not null)
        {
            reason = DiscountRules.Validate(discount, now.UtcNow, user.Id, registration.EventId);
        }

        if (discount is null || reason is not null)
        {
            throw new BusinessRuleException(reason ?? "DiscountNotFound", "Discount cannot be applied.");
        }

        registration.DiscountId = discount.Id;
        (registration.DiscountAmount, registration.FinalAmount) =
            InvoiceRules.ApplyDiscount(registration.OriginalAmount,
                DiscountRules.ComputeAmount(discount, registration.OriginalAmount));

        AuditWriter.Add(db, now.UtcNow, botId, ActorType.BotUser, ctx.ActorId,
            "Registration.ApplyDiscount", "Registration", registration.Id, success: true);

        await db.SaveChangesAsync(ct);

        return new ApplyDiscountResult(registration.DiscountAmount, registration.FinalAmount);
    }

    /// <summary>
    /// If this bot is a client bot (has AdminBotInstanceId), return the admin bot's Id
    /// so discounts created by admin are visible to the client bot.
    /// </summary>
    private async Task<Guid> ResolveEventBotIdAsync(Guid botId, CancellationToken ct)
    {
        var bot = await db.BotInstances
            .FirstOrDefaultAsync(b => b.Id == botId && b.DeletedAt == null, ct);
        return bot?.AdminBotInstanceId ?? botId;
    }
}


