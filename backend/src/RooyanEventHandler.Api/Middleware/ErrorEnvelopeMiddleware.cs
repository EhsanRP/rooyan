using System.Text.Json;
using FluentValidation;
using RooyanEventHandler.Application.Common;
using RooyanEventHandler.Contracts.Common;

namespace RooyanEventHandler.Api.Middleware;

/// <summary>
/// Converts expected application failures into the uniform error envelope
/// <c>{ code, message, details, traceId }</c> (spec §14) and logs unexpected
/// ones without leaking internals.
/// </summary>
public sealed class ErrorEnvelopeMiddleware(RequestDelegate next, ILogger<ErrorEnvelopeMiddleware> logger)
{
    /// <summary>Invokes the middleware for every request.</summary>
    /// <param name="context">Current HTTP context.</param>
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (ValidationException validation)
        {
            var details = validation.Errors
                .GroupBy(e => e.PropertyName)
                .ToDictionary(g => g.Key, g => g.Select(x => x.ErrorMessage).ToArray());

            logger.LogWarning("Validation failed on {Method} {Path}: {Details}",
                context.Request.Method, context.Request.Path, details);
            await WriteAsync(context, 400, "ValidationError", "One or more fields are invalid.", details);
        }
        catch (NotFoundException notFound)
        {
            logger.LogWarning(notFound, "Not found: {DetailedMessage}", notFound.DetailedMessage);
            await WriteAsync(context, 404, notFound.Code, notFound.Message, null);
        }
        catch (ForbiddenException forbidden)
        {
            logger.LogWarning(forbidden, "Forbidden: {DetailedMessage}", forbidden.DetailedMessage);
            await WriteAsync(context, 403, forbidden.Code, forbidden.Message, null);
        }
        catch (UnauthorizedException unauthorized)
        {
            logger.LogWarning(unauthorized, "Unauthorized: {DetailedMessage}", unauthorized.DetailedMessage);
            await WriteAsync(context, 401, unauthorized.Code, unauthorized.Message, null);
        }
        catch (ConflictException conflict)
        {
            logger.LogWarning(conflict, "Conflict: {DetailedMessage}", conflict.DetailedMessage);
            await WriteAsync(context, 409, conflict.Code, conflict.Message, null);
        }
        catch (BusinessRuleException rule)
        {
            logger.LogWarning(rule, "Business rule violated: {DetailedMessage}", rule.DetailedMessage);
            await WriteAsync(context, 422, rule.Code, rule.Message, null);
        }
        catch (Exception unexpected)
        {
            logger.LogError(unexpected, "Unhandled exception on {Method} {Path} | TraceId: {TraceId}",
                context.Request.Method, context.Request.Path, context.TraceIdentifier);
            await WriteAsync(context, 500, "InternalError", "An unexpected error occurred.", null);
        }
    }

    /// <summary>Writes the envelope JSON with a stable shape.</summary>
    private static async Task WriteAsync(
        HttpContext context, int status, string code, string message, object? details)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";

        var envelope = new ErrorEnvelope(
            Code: code,
            Message: message,
            Details: details,
            TraceId: context.TraceIdentifier);

        await context.Response.WriteAsync(JsonSerializer.Serialize(envelope));
    }
}
