using RooyanEventHandler.Contracts.Admin;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Events;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Settings;

// ═══════════════════════════ Contact methods ═══════════════════════════

/// <summary>Creates a contact entry shown in the bot's contact section.</summary>
public sealed record CreateContactMethodCommand : ICommand<Guid>, IAdminRequest
{
    /// <summary>Channel kind (Telegram/Instagram/Phone/…).</summary>
    public ContactMethodType Type { get; init; }

    /// <summary>Handle/link/number.</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>Optional display label.</summary>
    public string? DisplayLabel { get; init; }
}

/// <summary>Validates contact creation.</summary>
public sealed class CreateContactMethodValidator : AbstractValidator<CreateContactMethodCommand>
{
    /// <summary>Builds the rule set.</summary>
    public CreateContactMethodValidator()
    {
        RuleFor(x => x.Value).NotEmpty().MaximumLength(300);
        RuleFor(x => x.DisplayLabel).MaximumLength(100);
    }
}

/// <summary>Appends the entry at the end of the display order.</summary>
public sealed class CreateContactMethodHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<CreateContactMethodCommand, Guid>
{
    /// <inheritdoc />
    public async Task<Guid> Handle(CreateContactMethodCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var maxOrder = await db.ContactMethods
            .Where(c => c.BotInstanceId == botId)
            .MaxAsync(c => (int?)c.SortOrder, ct) ?? -1;

        var method = new ContactMethod
        {
            BotInstanceId = botId,
            Type = request.Type,
            Value = request.Value.Trim(),
            DisplayLabel = string.IsNullOrWhiteSpace(request.DisplayLabel) ? null : request.DisplayLabel.Trim(),
            SortOrder = maxOrder + 1,
            IsActive = true
        };
        db.ContactMethods.Add(method);

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Settings.AddContact", "ContactMethod", method.Id, success: true);

        await db.SaveChangesAsync(ct);
        return method.Id;
    }
}

/// <summary>Deletes (soft) a contact entry.</summary>
public sealed record DeleteContactMethodCommand(Guid Id) : ICommand, IAdminRequest;

/// <summary>Soft-deletes idempotently.</summary>
public sealed class DeleteContactMethodHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<DeleteContactMethodCommand>
{
    /// <inheritdoc />
    public async Task Handle(DeleteContactMethodCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var method = await db.ContactMethods
            .FirstOrDefaultAsync(c => c.Id == request.Id && c.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(ContactMethod), request.Id);

        if (method.DeletedAt is null)
        {
            method.DeletedAt = now.UtcNow;
            await db.SaveChangesAsync(ct);
        }
    }
}

// ═══════════════════════════ Channels ═══════════════════════════

/// <summary>Creates a promoted channel link.</summary>
public sealed record CreateChannelCommand : ICommand<Guid>, IAdminRequest
{
    /// <summary>Channel title.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Full https://t.me/… URL.</summary>
    public string TelegramUrl { get; init; } = string.Empty;
}

/// <summary>Validates channel creation.</summary>
public sealed class CreateChannelValidator : AbstractValidator<CreateChannelCommand>
{
    /// <summary>Builds the rule set.</summary>
    public CreateChannelValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(100);
        RuleFor(x => x.TelegramUrl).NotEmpty().Must(u => u.StartsWith("https://t.me/", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Channel URL must start with https://t.me/");
    }
}

/// <summary>Appends the channel at the end of the display order.</summary>
public sealed class CreateChannelHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<CreateChannelCommand, Guid>
{
    /// <inheritdoc />
    public async Task<Guid> Handle(CreateChannelCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var maxOrder = await db.Channels
            .Where(c => c.BotInstanceId == botId)
            .MaxAsync(c => (int?)c.SortOrder, ct) ?? -1;

        var channel = new Channel
        {
            BotInstanceId = botId,
            Title = request.Title.Trim(),
            TelegramUrl = request.TelegramUrl.Trim(),
            SortOrder = maxOrder + 1,
            IsActive = true
        };
        db.Channels.Add(channel);

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Settings.AddChannel", "Channel", channel.Id, success: true);

        await db.SaveChangesAsync(ct);
        return channel.Id;
    }
}

/// <summary>Deletes (soft) a channel.</summary>
public sealed record DeleteChannelCommand(Guid Id) : ICommand, IAdminRequest;

/// <summary>Soft-deletes idempotently.</summary>
public sealed class DeleteChannelHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<DeleteChannelCommand>
{
    /// <inheritdoc />
    public async Task Handle(DeleteChannelCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var channel = await db.Channels
            .FirstOrDefaultAsync(c => c.Id == request.Id && c.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(Channel), request.Id);

        if (channel.DeletedAt is null)
        {
            channel.DeletedAt = now.UtcNow;
            await db.SaveChangesAsync(ct);
        }
    }
}

// ═══════════════════════════ Payment methods ═══════════════════════════

/// <summary>Creates a receiving account (the bot owner's own account, spec §5.5).</summary>
public sealed record CreatePaymentMethodCommand : ICommand<Guid>, IAdminRequest
{
    /// <summary>Display title.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Bank name.</summary>
    public string BankName { get; init; } = string.Empty;

    /// <summary>Card number digits.</summary>
    public string CardNumber { get; init; } = string.Empty;

    /// <summary>Optional account/IBAN.</summary>
    public string? AccountNumber { get; init; }

    /// <summary>Make this the default receiving account (unsets the previous default).</summary>
    public bool MakeDefault { get; init; }
}

/// <summary>Validates payment-method creation.</summary>
public sealed class CreatePaymentMethodValidator : AbstractValidator<CreatePaymentMethodCommand>
{
    /// <summary>Builds the rule set.</summary>
    public CreatePaymentMethodValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(100);
        RuleFor(x => x.BankName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.CardNumber).NotEmpty().MaximumLength(30);
        RuleFor(x => x.AccountNumber).MaximumLength(40);
    }
}

/// <summary>
/// Creates the method enforcing the plan's MaxPaymentMethods limit; when
/// MakeDefault is set (or this is the first method) it becomes the single
/// active default (filtered unique index, spec §7).
/// </summary>
public sealed class CreatePaymentMethodHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    IFeatureLimitService features) : IRequestHandler<CreatePaymentMethodCommand, Guid>
{
    /// <inheritdoc />
    public async Task<Guid> Handle(CreatePaymentMethodCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        await features.EnsureBotWritableAsync(botId, ct);

        var activeCount = await db.PaymentMethods.CountAsync(m => m.BotInstanceId == botId && m.IsActive, ct);
        await features.EnsureWithinLimitAsync(botId, FeatureKeys.MaxPaymentMethods, activeCount, ct);

        var anyActive = activeCount > 0;
        var makeDefault = request.MakeDefault || !anyActive;

        if (makeDefault && anyActive)
        {
            // Only one active default may exist (DB-enforced); clear the old one first.
            foreach (var existing in await db.PaymentMethods
                         .Where(m => m.BotInstanceId == botId && m.IsActive && m.IsDefault)
                         .ToListAsync(ct))
            {
                existing.IsDefault = false;
            }
        }

        var method = new PaymentMethod
        {
            BotInstanceId = botId,
            Title = request.Title.Trim(),
            BankName = request.BankName.Trim(),
            CardNumber = request.CardNumber.Trim(),
            AccountNumber = string.IsNullOrWhiteSpace(request.AccountNumber) ? null : request.AccountNumber.Trim(),
            IsDefault = makeDefault,
            IsActive = true
        };
        db.PaymentMethods.Add(method);

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Settings.AddPaymentMethod", "PaymentMethod", method.Id, success: true);

        await db.SaveChangesAsync(ct);
        return method.Id;
    }
}

/// <summary>Deletes (soft) a receiving account.</summary>
public sealed record DeletePaymentMethodCommand(Guid Id) : ICommand, IAdminRequest;

/// <summary>
/// Soft-deletes; if the deleted row was the default, the default flag moves to
/// the oldest remaining active method so one default always exists.
/// </summary>
public sealed class DeletePaymentMethodHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<DeletePaymentMethodCommand>
{
    /// <inheritdoc />
    public async Task Handle(DeletePaymentMethodCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var method = await db.PaymentMethods
            .FirstOrDefaultAsync(m => m.Id == request.Id && m.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(PaymentMethod), request.Id);

        var wasDefault = method.IsDefault;
        if (method.DeletedAt is null)
        {
            method.DeletedAt = now.UtcNow;
            method.IsActive = false;
            method.IsDefault = false;
            await db.SaveChangesAsync(ct);
        }

        if (wasDefault)
        {
            var successor = await db.PaymentMethods
                .Where(m => m.BotInstanceId == botId && m.IsActive && m.DeletedAt == null)
                .OrderBy(m => m.CreatedAt)
                .FirstOrDefaultAsync(ct);

            if (successor is not null)
            {
                successor.IsDefault = true;
                await db.SaveChangesAsync(ct);
            }
        }
    }
}

/// <summary>Sets one active method as THE default (unsets others).</summary>
public sealed record SetDefaultPaymentMethodCommand(Guid Id) : ICommand, IAdminRequest;

/// <summary>Applies the default flag within the plan-uniqueness constraint.</summary>
public sealed class SetDefaultPaymentMethodHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<SetDefaultPaymentMethodCommand>
{
    /// <inheritdoc />
    public async Task Handle(SetDefaultPaymentMethodCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var target = await db.PaymentMethods
            .FirstOrDefaultAsync(m => m.Id == request.Id && m.BotInstanceId == botId && m.IsActive, ct)
            ?? throw new NotFoundException(nameof(PaymentMethod), request.Id);

        foreach (var other in await db.PaymentMethods
                     .Where(m => m.BotInstanceId == botId && m.IsActive && m.IsDefault && m.Id != target.Id)
                     .ToListAsync(ct))
        {
            other.IsDefault = false;
        }

        target.IsDefault = true;

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Settings.SetDefaultPaymentMethod", "PaymentMethod", target.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}

// ═══════════════════════════ Admin list views ═══════════════════════════

/// <summary>Lists every contact entry (incl. inactive) for the admin settings menu.</summary>
public sealed record ListAllContactMethodsQuery : IQuery<List<ContactMethodAdminDto>>, IAdminRequest;

/// <summary>Returns all entries, active first.</summary>
public sealed class ListAllContactMethodsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListAllContactMethodsQuery, List<ContactMethodAdminDto>>
{
    /// <inheritdoc />
    public async Task<List<ContactMethodAdminDto>> Handle(ListAllContactMethodsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        return await db.ContactMethods
            .AsNoTracking()
            .Where(c => c.BotInstanceId == botId && c.DeletedAt == null)
            .OrderByDescending(c => c.IsActive).ThenBy(c => c.SortOrder)
            .Select(c => new ContactMethodAdminDto(c.Id, c.Type, c.Value, c.DisplayLabel, c.IsActive))
            .ToListAsync(ct);
    }
}

/// <summary>Lists every channel (incl. inactive) for the admin settings menu.</summary>
public sealed record ListAllChannelsQuery : IQuery<List<ChannelAdminDto>>, IAdminRequest;

/// <summary>Returns all channels, active first.</summary>
public sealed class ListAllChannelsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListAllChannelsQuery, List<ChannelAdminDto>>
{
    /// <inheritdoc />
    public async Task<List<ChannelAdminDto>> Handle(ListAllChannelsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        return await db.Channels
            .AsNoTracking()
            .Where(c => c.BotInstanceId == botId && c.DeletedAt == null)
            .OrderByDescending(c => c.IsActive).ThenBy(c => c.SortOrder)
            .Select(c => new ChannelAdminDto(c.Id, c.Title, c.TelegramUrl, c.IsActive))
            .ToListAsync(ct);
    }
}

/// <summary>Lists every receiving account (incl. inactive) for the admin settings menu.</summary>
public sealed record ListAllPaymentMethodsQuery : IQuery<List<PaymentMethodAdminDto>>, IAdminRequest;

/// <summary>Returns all accounts, default+active first.</summary>
public sealed class ListAllPaymentMethodsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListAllPaymentMethodsQuery, List<PaymentMethodAdminDto>>
{
    /// <inheritdoc />
    public async Task<List<PaymentMethodAdminDto>> Handle(ListAllPaymentMethodsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        return await db.PaymentMethods
            .AsNoTracking()
            .Where(m => m.BotInstanceId == botId && m.DeletedAt == null)
            .OrderByDescending(m => m.IsActive).ThenByDescending(m => m.IsDefault).ThenBy(m => m.CreatedAt)
            .Select(m => new PaymentMethodAdminDto(
                m.Id, m.Title, m.BankName, m.CardNumber, m.AccountNumber, m.IsDefault, m.IsActive))
            .ToListAsync(ct);
    }
}


