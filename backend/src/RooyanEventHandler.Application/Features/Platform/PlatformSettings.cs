using System.Text.Json;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Domain.Entities;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Platform;

/// <summary>
/// Platform-wide setting keys. The ONLY stable contract today is
/// <see cref="RegistrationsAfterExpiryKey"/> — the G2 toggle that decides
/// whether registrations keep working after a FULL subscription expiry.
/// </summary>
public static class PlatformSettingKeys
{
    /// <summary>"allowed" | "blocked" — default (decision 2026-10-19): "blocked".</summary>
    public const string RegistrationsAfterExpiryKey = "Registrations.AfterExpiry";

    /// <summary>Allowed values of <see cref="RegistrationsAfterExpiryKey"/>.</summary>
    public static readonly string[] RegistrationsAfterExpiryValues = ["allowed", "blocked"];

    /// <summary>Default value when the row is missing (decision 3: blocked).</summary>
    public const string RegistrationsAfterExpiryDefault = "blocked";
}

/// <summary>Reads the registrations-after-expiry toggle (platform scope — owner menu).</summary>
public sealed record GetRegistrationsAfterExpiryQuery : IQuery<string>;

/// <summary>Returns the stored toggle value, or the default when the row is missing.</summary>
public sealed class GetRegistrationsAfterExpiryHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<GetRegistrationsAfterExpiryQuery, string>
{
    /// <inheritdoc />
    public async Task<string> Handle(GetRegistrationsAfterExpiryQuery request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        var value = await db.PlatformSettings.AsNoTracking()
            .Where(s => s.Key == PlatformSettingKeys.RegistrationsAfterExpiryKey)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);

        return value is "allowed" or "blocked" ? value : PlatformSettingKeys.RegistrationsAfterExpiryDefault;
    }
}

/// <summary>Writes the registrations-after-expiry toggle (platform scope, audited).</summary>
public sealed record SetRegistrationsAfterExpiryCommand(string Value) : ICommand<Unit>;

/// <summary>Rejects anything other than allowed/blocked; upserts create-if-missing.</summary>
public sealed class SetRegistrationsAfterExpiryValidator : AbstractValidator<SetRegistrationsAfterExpiryCommand>
{
    /// <summary>Builds the rule set.</summary>
    public SetRegistrationsAfterExpiryValidator()
    {
        RuleFor(x => x.Value)
            .Must(v => v is "allowed" or "blocked")
            .WithMessage("Value must be 'allowed' or 'blocked'.");
    }
}

/// <summary>Upserts the toggle row; never touches other keys.</summary>
public sealed class SetRegistrationsAfterExpiryHandler(IAppDbContext db, ICurrentContext ctx, IDateTime now)
    : IRequestHandler<SetRegistrationsAfterExpiryCommand, Unit>
{
    /// <inheritdoc />
    public async Task<Unit> Handle(SetRegistrationsAfterExpiryCommand request, CancellationToken ct)
    {
        if (!ctx.IsPlatformScope)
        {
            throw new ForbiddenException("Platform scope required.");
        }

        var row = await db.PlatformSettings
            .FirstOrDefaultAsync(s => s.Key == PlatformSettingKeys.RegistrationsAfterExpiryKey, ct);

        if (row is null)
        {
            db.PlatformSettings.Add(new PlatformSetting
            {
                Key = PlatformSettingKeys.RegistrationsAfterExpiryKey,
                Value = request.Value
            });
        }
        else
        {
            row.Value = request.Value;
        }

        AuditWriter.Add(db, now.UtcNow, null, ActorType.PlatformOwner, ctx.ActorId,
            "PlatformSetting.Set", "PlatformSetting", null,
            success: true,
            metadata: new { Key = PlatformSettingKeys.RegistrationsAfterExpiryKey, request.Value });

        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
