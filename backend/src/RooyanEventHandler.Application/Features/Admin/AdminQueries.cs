using RooyanEventHandler.Contracts.Admin;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Events;
using RooyanEventHandler.Contracts.Common;
using RooyanEventHandler.Contracts.Payments;
using RooyanEventHandler.Contracts.Public;
using RooyanEventHandler.Contracts.Registrations;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Admin;

/// <summary>Resolves all client bot IDs linked to an admin bot for cross-tenant queries.</summary>
internal static class ClientBotResolver
{
    public static IQueryable<Guid> GetClientBotIds(IAppDbContext db, Guid adminBotId) =>
        db.BotInstances
            .Where(b => b.AdminBotInstanceId == adminBotId && b.DeletedAt == null)
            .Select(b => b.Id);
}

/// <summary>Receipts awaiting review (spec §12 PaymentReview → admin bot menu).</summary>
public sealed record ListPendingPaymentsQuery : IQuery<List<PendingPaymentDto>>, IAdminRequest;

/// <summary>Returns ReceiptSubmitted payments, oldest first, capped at 50.</summary>
public sealed class ListPendingPaymentsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListPendingPaymentsQuery, List<PendingPaymentDto>>
{
    /// <inheritdoc />
    public async Task<List<PendingPaymentDto>> Handle(ListPendingPaymentsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        // Payment has no Registration navigation; join explicitly.
        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        return await (from p in db.Payments
                      join r in db.Registrations on p.RegistrationId equals r.Id
                      join e in db.Events on r.EventId equals e.Id
                      join u in db.BotUsers on r.BotUserId equals u.Id
                      where clientBotIds.Contains(p.BotInstanceId)
                            && p.Status == PaymentStatus.ReceiptSubmitted
                      orderby p.SubmittedAt
                      select new PendingPaymentDto(
                          p.Id,
                          p.RegistrationId,
                          r.EventId,
                          e.Name,
                          p.Amount,
                          ((u.FirstName ?? "") + " " + (u.LastName ?? "")).Trim(),
                          u.TelegramUserId,
                          p.SubmittedAt ?? p.CreatedAt,
                          db.ReceiptSubmissions.Where(s => s.PaymentId == p.Id && s.DeletedAt == null)
                              .Sum(s => s.Files.Count)))
            .Take(50)
            .ToListAsync(ct);
    }
}

/// <summary>Active receiving accounts shown to users at the payment step.</summary>
public sealed record ListActivePaymentMethodsQuery : IQuery<List<PaymentMethodDto>>;

/// <summary>Returns active payment methods, default first.</summary>
public sealed class ListActivePaymentMethodsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListActivePaymentMethodsQuery, List<PaymentMethodDto>>
{
    /// <inheritdoc />
    public async Task<List<PaymentMethodDto>> Handle(ListActivePaymentMethodsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");

        return await db.PaymentMethods
            .AsNoTracking()
            .Where(m => m.BotInstanceId == botId && m.IsActive)
            .OrderByDescending(m => m.IsDefault)
            .ThenBy(m => m.CreatedAt)
            .Select(m => new PaymentMethodDto(m.Id, m.Title, m.BankName, m.CardNumber,
                m.AccountNumber, m.IsDefault))
            .ToListAsync(ct);
    }
}

/// <summary>Edit requests awaiting review (spec §9.2).</summary>
public sealed record ListPendingEditRequestsQuery : IQuery<List<PendingEditRequestDto>>, IAdminRequest;

/// <summary>Returns pending edit requests with requester info, oldest first.</summary>
public sealed class ListPendingEditRequestsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListPendingEditRequestsQuery, List<PendingEditRequestDto>>
{
    /// <inheritdoc />
    public async Task<List<PendingEditRequestDto>> Handle(ListPendingEditRequestsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        return await (from er in db.RegistrationEditRequests
                      join u in db.BotUsers on er.RequestedByBotUserId equals u.Id
                      where clientBotIds.Contains(er.BotInstanceId) && er.Status == RegistrationEditRequestStatus.Pending
                      orderby er.CreatedAt
                      select new PendingEditRequestDto(
                          er.Id,
                          er.RegistrationId,
                          ((u.FirstName ?? "") + " " + (u.LastName ?? "")).Trim(),
                          u.TelegramUserId,
                          er.CreatedAt))
            .Take(50)
            .ToListAsync(ct);
    }
}

/// <summary>Paginated participant list for one event (spec §14 GET /api/events/{id}/participants).</summary>
public sealed record ListEventParticipantsQuery :
    PagedRequest,
    IQuery<PagedResult<EventParticipantDto>>,
    IAdminRequest
{
    /// <summary>Target event.</summary>
    public Guid EventId { get; init; }
}

/// <summary>Returns ordered rows (main participant of each registration first).</summary>
public sealed class ListEventParticipantsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListEventParticipantsQuery, PagedResult<EventParticipantDto>>
{
    /// <inheritdoc />
    public async Task<PagedResult<EventParticipantDto>> Handle(ListEventParticipantsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        var query = db.RegistrationParticipants
            .AsNoTracking()
            .Where(rp => clientBotIds.Contains(rp.Registration.BotInstanceId) &&
                         rp.Registration.EventId == request.EventId &&
                         rp.DeletedAt == null);

        var total = await query.CountAsync(ct);

        var items = await query
            .OrderBy(rp => rp.Registration.CreatedAt).ThenBy(rp => rp.Position)
            .Skip((Math.Max(1, request.Page) - 1) * request.PageSize)
            .Take(request.PageSize)
            .Select(rp => new EventParticipantDto(
                rp.Id,
                rp.RegistrationId,
                rp.PersonId,
                rp.Registration.BotUserId,
                rp.Registration.BotUser.TelegramUserId,
                rp.Person.FirstName,
                rp.Person.LastName,
                rp.Person.PhoneNumberNormalized,
                rp.IsMain,
                rp.Registration.Status.ToString()))
            .ToListAsync(ct);

        return new PagedResult<EventParticipantDto>(items, request.Page, request.PageSize, total);
    }
}


