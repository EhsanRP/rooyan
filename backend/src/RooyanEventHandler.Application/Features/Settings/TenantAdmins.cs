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

/// <summary>Admin account row for the settings menu (never exposes hashes — there are none).</summary>
public sealed record TenantAdminDto(
    Guid Id,
    long TelegramUserId,
    string Username,
    BotAdminRole Role,
    bool IsActive);

/// <summary>Lists the tenant's admin accounts (spec §5.2 BotAdmin management).</summary>
public sealed record ListTenantAdminsQuery : IQuery<List<TenantAdminDto>>, IAdminRequest;

/// <summary>Returns all admins, SuperAdmin first.</summary>
public sealed class ListTenantAdminsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListTenantAdminsQuery, List<TenantAdminDto>>
{
    /// <inheritdoc />
    public async Task<List<TenantAdminDto>> Handle(ListTenantAdminsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        return await db.BotAdmins
            .AsNoTracking()
            .Where(a => a.BotInstanceId == botId && a.DeletedAt == null)
            .OrderByDescending(a => a.Role).ThenBy(a => a.Username)
            .Select(a => new TenantAdminDto(a.Id, a.TelegramUserId, a.Username, a.Role, a.IsActive))
            .ToListAsync(ct);
    }
}

/// <summary>Adds a standard admin (spec §3: only the owner-seeded SuperAdmin is special).</summary>
public sealed record AddTenantAdminCommand : ICommand<Guid>, IAdminRequest
{
    /// <summary>Admin's Telegram user id.</summary>
    public long TelegramUserId { get; init; }

    /// <summary>Display @username.</summary>
    public string Username { get; init; } = string.Empty;
}

/// <summary>Validates the new admin's shape.</summary>
public sealed class AddTenantAdminValidator : AbstractValidator<AddTenantAdminCommand>
{
    /// <summary>Builds the rule set.</summary>
    public AddTenantAdminValidator()
    {
        RuleFor(x => x.TelegramUserId).GreaterThan(0);
        RuleFor(x => x.Username).NotEmpty().MaximumLength(64);
    }
}

/// <summary>
/// Creates the admin row enforcing MaxAdmins and the active-Telegram uniqueness
/// rule (spec §7). Role is always standard Admin — SuperAdmin is immutable.
/// </summary>
public sealed class AddTenantAdminHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now,
    IFeatureLimitService features) : IRequestHandler<AddTenantAdminCommand, Guid>
{
    /// <inheritdoc />
    public async Task<Guid> Handle(AddTenantAdminCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        await features.EnsureBotWritableAsync(botId, ct);

        var activeCount = await db.BotAdmins
            .CountAsync(a => a.BotInstanceId == botId && a.IsActive, ct);
        await features.EnsureWithinLimitAsync(botId, FeatureKeys.MaxAdmins, activeCount, ct);

        var duplicate = await db.BotAdmins.AnyAsync(a =>
            a.BotInstanceId == botId && a.IsActive && a.TelegramUserId == request.TelegramUserId, ct);
        if (duplicate)
        {
            throw new ConflictException("DuplicateAdmin", "This Telegram user is already an active admin.");
        }

        var admin = new BotAdmin
        {
            BotInstanceId = botId,
            TelegramUserId = request.TelegramUserId,
            Username = request.Username.TrimStart('@'),
            Role = BotAdminRole.Admin,
            IsActive = true
        };
        db.BotAdmins.Add(admin);

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Settings.AddAdmin", "BotAdmin", admin.Id, success: true);

        await db.SaveChangesAsync(ct);
        return admin.Id;
    }
}

/// <summary>Edits an admin's username and/or active flag.</summary>
public sealed record UpdateTenantAdminCommand : ICommand, IAdminRequest
{
    /// <summary>Target admin.</summary>
    public Guid Id { get; init; }

    /// <summary>New username (null = unchanged).</summary>
    public string? Username { get; init; }

    /// <summary>Active switch (null = unchanged).</summary>
    public bool? IsActive { get; init; }
}

/// <summary>
/// Applies edits. Protection rules (spec §3/§5.2): the SuperAdmin row can never
/// be deactivated — only its username may change.
/// </summary>
public sealed class UpdateTenantAdminHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<UpdateTenantAdminCommand>
{
    /// <inheritdoc />
    public async Task Handle(UpdateTenantAdminCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var admin = await db.BotAdmins
            .FirstOrDefaultAsync(a => a.Id == request.Id && a.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(BotAdmin), request.Id);

        if (request.Username is not null)
        {
            admin.Username = request.Username.TrimStart('@');
        }

        if (request.IsActive is { } active)
        {
            if (admin.Role == BotAdminRole.SuperAdmin && !active)
            {
                throw new ConflictException("SuperAdminProtected",
                    "The SuperAdmin account cannot be deactivated (spec §3).");
            }

            admin.IsActive = active;
        }

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Settings.UpdateAdmin", "BotAdmin", admin.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Deletes (soft) an admin account.</summary>
public sealed record DeleteTenantAdminCommand(Guid Id) : ICommand, IAdminRequest;

/// <summary>Refuses to delete the protected SuperAdmin row (spec §3).</summary>
public sealed class DeleteTenantAdminHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<DeleteTenantAdminCommand>
{
    /// <inheritdoc />
    public async Task Handle(DeleteTenantAdminCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var admin = await db.BotAdmins
            .FirstOrDefaultAsync(a => a.Id == request.Id && a.BotInstanceId == botId, ct)
            ?? throw new NotFoundException(nameof(BotAdmin), request.Id);

        if (admin.Role == BotAdminRole.SuperAdmin)
        {
            throw new ConflictException("SuperAdminProtected",
                "The SuperAdmin account cannot be deleted (spec §3).");
        }

        admin.DeletedAt = now.UtcNow;
        admin.IsActive = false;

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Settings.DeleteAdmin", "BotAdmin", admin.Id, success: true);

        await db.SaveChangesAsync(ct);
    }
}

