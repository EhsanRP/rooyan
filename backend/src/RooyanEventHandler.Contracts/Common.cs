using RooyanEventHandler.Domain.Enums;

namespace RooyanEventHandler.Contracts.Common;

/// <summary>
/// Uniform error envelope for every non-2xx response (spec §14):
/// <c>{ code, message, details, traceId }</c>.
/// </summary>
public sealed record ErrorEnvelope(
    string Code,
    string Message,
    object? Details,
    string TraceId);

/// <summary>Server-side pagination wrapper used by all list endpoints (spec §10).</summary>
/// <typeparam name="T">Item type.</typeparam>
public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount)
{
    /// <summary>Total pages for the given page size.</summary>
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

/// <summary>Standard paged query parameters.</summary>
public record PagedRequest
{
    /// <summary>1-based page number.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Items per page (bounded server-side).</summary>
    public int PageSize { get; init; } = 20;
}
