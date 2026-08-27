using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Admin;
using RooyanEventHandler.Contracts.Statistics;
using RooyanEventHandler.Domain.Enums;
using RooyanEventHandler.Domain.Rules;

namespace RooyanEventHandler.Application.Features.Statistics;

/// <summary>
/// Tenant aggregate statistics (owner-confirmed scope):
/// total income, total registrations, average registrations per event,
/// discount usage split public/private (spec §27 item 9).
/// </summary>
public sealed record GetStatisticsQuery : IQuery<StatisticsDto>, IAdminRequest;

/// <summary>Executes all aggregates in a small number of set-based queries.</summary>
public sealed class GetStatisticsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<GetStatisticsQuery, StatisticsDto>
{
    /// <inheritdoc />
    public async Task<StatisticsDto> Handle(GetStatisticsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        // Income: approved payments minus recorded refunds (spec §5.5).
        var approved = await db.Payments
            .Where(p => clientBotIds.Contains(p.BotInstanceId) && p.Status == PaymentStatus.Approved)
            .SumAsync(p => (long?)p.Amount, ct) ?? 0;

        var refunds = await db.RefundRecords
            .Where(r => (r.BotInstanceId == botId || clientBotIds.Contains(r.BotInstanceId)) && r.IsRefunded)
            .SumAsync(r => (long?)r.Amount, ct) ?? 0;

        var totalRegistrations = await db.Registrations
            .CountAsync(r => clientBotIds.Contains(r.BotInstanceId) && r.Status == RegistrationStatus.Confirmed, ct);

        var totalEvents = await db.Events
            .CountAsync(e => (e.BotInstanceId == botId || clientBotIds.Contains(e.BotInstanceId)) && e.DeletedAt == null &&
                             e.Status != EventStatus.Cancelled, ct);

        var average = totalEvents == 0 ? 0 : Math.Round(totalRegistrations / (double)totalEvents, 2);

        // Discount usage per scope: count redemptions and saved amounts.
        var publicUsage = await SumUsageAsync(DiscountScopeType.Public, ct);
        var privateUsage = await SumUsageAsync(DiscountScopeType.Private, ct);

        return new StatisticsDto(
            TotalIncomeRial: approved,
            TotalRefundsRial: refunds,
            NetIncomeRial: RevenueRules.ComputeNetRevenue(approved, refunds),
            TotalRegistrations: totalRegistrations,
            TotalEvents: totalEvents,
            AverageRegistrationsPerEvent: average,
            PublicDiscountUsage: publicUsage,
            PrivateDiscountUsage: privateUsage);

        // Sums redemption count/amount joined to discounts of one scope.
        async Task<DiscountUsageSummaryDto> SumUsageAsync(Domain.Enums.DiscountScopeType scope, CancellationToken token)
        {
            var query = from redemption in db.DiscountRedemptions
                        join discount in db.Discounts on redemption.DiscountId equals discount.Id
                        where clientBotIds.Contains(redemption.BotInstanceId) && discount.ScopeType == scope
                        select redemption.Amount;

            var times = await query.CountAsync(token);
            var amount = await query.SumAsync(x => (long?)x, token) ?? 0;
            return new DiscountUsageSummaryDto(times, amount);
        }
    }
}
