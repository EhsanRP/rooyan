using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Events;
using RooyanEventHandler.Contracts.Settings;
using RooyanEventHandler.Domain.Entities;

namespace RooyanEventHandler.Application.Features.Settings;

/// <summary>Reads effective bot settings (per-bot overrides over configuration defaults).</summary>
public sealed record GetSettingsQuery : IQuery<BotSettingsDto>, IAdminRequest;

/// <summary>Returns the merged typed settings view.</summary>
public sealed class GetSettingsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<GetSettingsQuery, BotSettingsDto>
{
    /// <inheritdoc />
    public async Task<BotSettingsDto> Handle(GetSettingsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var dto = new BotSettingsDto();

        var rows = await db.BotSettings
            .AsNoTracking()
            .Where(s => s.BotInstanceId == botId)
            .ToDictionaryAsync(s => s.Key, s => s.ValueJson, ct);

        if (rows.TryGetValue("Invoice.ValidInMinutes", out var v1) && int.TryParse(v1.Trim('"'), out var a))
        {
            dto.InvoiceValidInMinutes = a;
        }

        if (rows.TryGetValue("Invoice.ExpirationWarningInMinutes", out var v2) && int.TryParse(v2.Trim('"'), out var b))
        {
            dto.InvoiceExpirationWarningInMinutes = b;
        }

        if (rows.TryGetValue("Event.ReminderHours", out var v3) && int.TryParse(v3.Trim('"'), out var c))
        {
            dto.EventReminderHours = c;
        }

        if (rows.TryGetValue("Event.NotifyOnNewEvent", out var v4) && bool.TryParse(v4.Trim('"'), out var d))
        {
            dto.NotifyOnNewEvent = d;
        }

        return dto;
    }
}

/// <summary>Updates per-bot settings; unknown keys are rejected to keep the surface typed.</summary>
public sealed record UpdateSettingsCommand : ICommand, IAdminRequest
{
    /// <summary>Invoice validity window minutes (null = unchanged).</summary>
    public int? InvoiceValidInMinutes { get; init; }

    /// <summary>Warning lead-time minutes.</summary>
    public int? InvoiceExpirationWarningInMinutes { get; init; }

    /// <summary>Reminder lead hours.</summary>
    public int? EventReminderHours { get; init; }

    /// <summary>New-event notification switch.</summary>
    public bool? NotifyOnNewEvent { get; init; }
}

/// <summary>Persists changed keys as BotSetting rows.</summary>
public sealed class UpdateSettingsHandler(
    IAppDbContext db,
    ICurrentContext ctx,
    IDateTime now) : IRequestHandler<UpdateSettingsCommand>
{
    /// <inheritdoc />
    public async Task Handle(UpdateSettingsCommand request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);
        var adminId = Guid.TryParse(ctx.ActorId, out var aid) ? aid : (Guid?)null;

        // Upsert each provided key.
        await UpsertAsync("Invoice.ValidInMinutes", request.InvoiceValidInMinutes, ct);
        await UpsertAsync("Invoice.ExpirationWarningInMinutes", request.InvoiceExpirationWarningInMinutes, ct);
        await UpsertAsync("Event.ReminderHours", request.EventReminderHours, ct);
        await UpsertAsync("Event.NotifyOnNewEvent", request.NotifyOnNewEvent, ct);

        AuditWriter.Add(db, now.UtcNow, botId, ctx.ActorType, ctx.ActorId,
            "Settings.Update", "BotSetting", botId, success: true);

        await db.SaveChangesAsync(ct);

        // Adds or updates one setting row when the incoming value is present.
        async Task UpsertAsync<T>(string key, T? value, CancellationToken token) where T : struct
        {
            if (value is null)
            {
                return;
            }

            var row = await db.BotSettings
                .FirstOrDefaultAsync(s => s.BotInstanceId == botId && s.Key == key, token);

            if (row is null)
            {
                row = new BotSetting
                {
                    BotInstanceId = botId,
                    Key = key,
                    ValueJson = JsonSerializer.Serialize(value.Value),
                    UpdatedByAdminId = adminId
                };
                db.BotSettings.Add(row);
            }
            else
            {
                row.ValueJson = JsonSerializer.Serialize(value.Value);
                row.UpdatedByAdminId = adminId;
            }
        }
    }
}
