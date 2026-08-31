using MediatR;
using Microsoft.EntityFrameworkCore;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Application.Features.Admin;

namespace RooyanEventHandler.Application.Features.Payments;

/// <summary>Receipt file info for one payment, in album order.</summary>
public sealed record ReceiptFileInfo(
    string AdminFileId,
    string ClientFileId,
    string MimeType,
    long SizeBytes);

/// <summary>Receipt file info for one payment, in album order.</summary>
public sealed record ListPaymentReceiptsQuery(Guid PaymentId)
    : IQuery<List<ReceiptFileInfo>>, IAdminRequest;

/// <summary>Returns the receipt file content by payment id and file index.</summary>
public sealed record GetReceiptFileContentQuery(Guid PaymentId, int FileIndex)
    : IQuery<(byte[] Content, string MimeType, string FileName)?>, IAdminRequest;

/// <summary>
/// Returns the AdminFileId and ClientFileId of each receipt file (oldest batch first, then
/// album order) so the admin bot can render the photo/album beside the card.
/// </summary>
public sealed class ListPaymentReceiptsHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<ListPaymentReceiptsQuery, List<ReceiptFileInfo>>
{
    /// <inheritdoc />
    public async Task<List<ReceiptFileInfo>> Handle(ListPaymentReceiptsQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);

        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        return await (from f in db.ReceiptFiles
                      join s in db.ReceiptSubmissions on f.SubmissionId equals s.Id
                      where f.DeletedAt == null &&
                            s.PaymentId == request.PaymentId &&
                            clientBotIds.Contains(s.BotInstanceId)
                      orderby s.SubmittedAt, f.SortOrder
                      select new ReceiptFileInfo(f.AdminFileId, f.ClientFileId, f.MimeType, f.SizeBytes))
            .ToListAsync(ct);
    }
}

/// <summary>Returns receipt file content from DB.</summary>
public sealed class GetReceiptFileContentHandler(IAppDbContext db, ICurrentContext ctx)
    : IRequestHandler<GetReceiptFileContentQuery, (byte[] Content, string MimeType, string FileName)?>
{
    public async Task<(byte[] Content, string MimeType, string FileName)?> Handle(
        GetReceiptFileContentQuery request, CancellationToken ct)
    {
        var botId = ctx.BotInstanceId ?? throw new ForbiddenException("Bot credential required.");
        AdminGuard.EnsureBotAdmin(ctx);
        var clientBotIds = ClientBotResolver.GetClientBotIds(db, botId);

        var file = await (from f in db.ReceiptFiles
                          join s in db.ReceiptSubmissions on f.SubmissionId equals s.Id
                          where f.DeletedAt == null &&
                                s.PaymentId == request.PaymentId &&
                                clientBotIds.Contains(s.BotInstanceId) &&
                                f.FileContent != null
                          orderby s.SubmittedAt, f.SortOrder
                          select f)
            .Skip(request.FileIndex)
            .FirstOrDefaultAsync(ct);

        if (file?.FileContent is null) return null;
        var fileName = $"receipt_{request.FileIndex}{(file.MimeType.Contains("png") ? ".png" : ".jpg")}";
        return (file.FileContent, file.MimeType, fileName);
    }
}
