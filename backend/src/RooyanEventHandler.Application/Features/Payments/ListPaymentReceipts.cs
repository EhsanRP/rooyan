using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Admin;

namespace RooyanEventHandler.Application.Features.Payments;

/// <summary>Telegram file ids of every receipt file for one payment, in album order.</summary>
public sealed record ListPaymentReceiptsQuery(Guid PaymentId)
    : IQuery<List<string>>, IAdminRequest;

/// <summary>
/// Returns the TelegramFileId of each receipt file (oldest batch first, then
/// album order) so the admin bot can render the photo/album beside the card.
/// </summary>
public sealed class ListPaymentReceiptsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListPaymentReceiptsQuery, List<string>>
{
    /// <inheritdoc />
    public async Task<List<string>> Handle(ListPaymentReceiptsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        // PaymentReceiptFile has no back-navigation to its submission — join explicitly.
        return await (from f in db.ReceiptFiles
                      join s in db.ReceiptSubmissions on f.SubmissionId equals s.Id
                      where f.DeletedAt == null &&
                            s.PaymentId == request.PaymentId &&
                            clientBotIds.Contains(s.BotInstanceId)
                      orderby s.SubmittedAt, f.SortOrder
                      select f.TelegramFileId)
            .ToListAsync(ct);
    }
}
