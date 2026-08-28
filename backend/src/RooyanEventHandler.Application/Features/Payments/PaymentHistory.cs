using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Admin;
using RooyanEventHandler.Contracts.Admin;
using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Application.Features.Payments;

/// <summary>Payment history for an event participant (admin bot - سوابق پرداخت).</summary>
public sealed record ListPaymentHistoryQuery : IQuery<List<PaymentHistoryDto>>, IAdminRequest
{
    public Guid EventId { get; init; }
    public Guid BotUserId { get; init; }
}

public sealed record PaymentHistoryDto(
    Guid PaymentId,
    Guid RegistrationId,
    long Amount,
    string Status,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? ReviewedAt,
    string EventName,
    string PayerName,
    int ReceiptFileCount);

public sealed class ListPaymentHistoryHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListPaymentHistoryQuery, List<PaymentHistoryDto>>
{
    public async Task<List<PaymentHistoryDto>> Handle(ListPaymentHistoryQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);
        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        var payments = await (from p in db.Payments
                      join r in db.Registrations on p.RegistrationId equals r.Id
                      join e in db.Events on r.EventId equals e.Id
                      join u in db.BotUsers on r.BotUserId equals u.Id
                      where clientBotIds.Contains(p.BotInstanceId)
                            && r.EventId == request.EventId
                            && r.BotUserId == request.BotUserId
                            && p.Status == PaymentStatus.Approved
                      orderby p.CreatedAt descending
                      select new PaymentHistoryDto(
                          p.Id,
                          p.RegistrationId,
                          p.Amount,
                          p.Status.ToString(),
                          p.SubmittedAt,
                          p.ApprovedAt,
                          e.Name,
                          ((u.FirstName ?? "") + " " + (u.LastName ?? "")).Trim(),
                          db.ReceiptSubmissions.Where(s => s.PaymentId == p.Id && s.DeletedAt == null).Sum(s => s.Files.Count)))
            .ToListAsync(ct);
        return payments;
    }
}
