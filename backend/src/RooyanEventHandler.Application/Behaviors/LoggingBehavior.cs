using MediatR;
using Microsoft.Extensions.Logging;

namespace RooyanEventHandler.Application.Behaviors;

/// <summary>
/// Pipeline behavior logging every request/response pair with duration.
/// Exceptions are logged with full context then rethrown for the API layer's
/// error-envelope middleware. Never logs payloads of financial requests in
/// detail — only ids and types (spec §23).
/// </summary>
/// <typeparam name="TRequest">Request type.</typeparam>
/// <typeparam name="TResponse">Response type.</typeparam>
public sealed class LoggingBehavior<TRequest, TResponse>(ILogger<LoggingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    /// <inheritdoc />
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var name = typeof(TRequest).Name;
        var start = DateTimeOffset.UtcNow;

        try
        {
            var response = await next(cancellationToken);
            logger.LogInformation(
                "Handled {Request} in {ElapsedMs} ms",
                name,
                (DateTimeOffset.UtcNow - start).TotalMilliseconds);
            return response;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "FAILED {Request} after {ElapsedMs} ms",
                name,
                (DateTimeOffset.UtcNow - start).TotalMilliseconds);
            throw;
        }
    }
}
