using System.Buffers;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Serilog.Context;

namespace RooyanEventHandler.Api.Middleware;

/// <summary>
/// Comprehensive request/response logging with full context and data.
/// Logs: method, path, query, headers (sanitized), body, response status, duration, correlation ID, user info.
/// </summary>
public sealed class DetailedRequestLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<DetailedRequestLoggingMiddleware> _logger;
    private readonly IConfiguration _configuration;

    public DetailedRequestLoggingMiddleware(
        RequestDelegate next,
        ILogger<DetailedRequestLoggingMiddleware> logger,
        IConfiguration configuration)
    {
        _next = next;
        _logger = logger;
        _configuration = configuration;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.TraceIdentifier;
        var stopwatch = Stopwatch.StartNew();
        var startTime = DateTimeOffset.UtcNow;

        // Extract user info from claims
        var botInstanceId = context.User.FindFirst("bot_instance_id")?.Value;
        var telegramUserId = context.User.FindFirst("actor_telegram_id")?.Value;
        var actorType = context.User.FindFirst("actor_type")?.Value;

        // Enrich all logs within this request with correlation ID and user context
        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (LogContext.PushProperty("RequestPath", context.Request.Path))
        using (LogContext.PushProperty("RequestMethod", context.Request.Method))
        using (LogContext.PushProperty("UserAgent", context.Request.Headers.UserAgent.FirstOrDefault()))
        using (LogContext.PushProperty("ClientIp", GetClientIp(context)))
        using (LogContext.PushProperty("BotInstanceId", botInstanceId))
        using (LogContext.PushProperty("TelegramUserId", telegramUserId))
        using (LogContext.PushProperty("ActorType", actorType))
        {
            // Read and log request
            var requestBody = await ReadRequestBodyAsync(context.Request);
            LogRequest(context, requestBody, startTime);

            // Capture response
            var originalBodyStream = context.Response.Body;
            using var responseBodyStream = new MemoryStream();
            context.Response.Body = responseBodyStream;

            try
            {
                await _next(context);
            }
            finally
            {
                stopwatch.Stop();
                context.Response.Body = originalBodyStream;

                var responseBody = await ReadResponseBodyAsync(responseBodyStream);
                LogResponse(context, responseBody, stopwatch.ElapsedMilliseconds, startTime);

                await responseBodyStream.CopyToAsync(originalBodyStream);
            }
        }
    }

    private async Task<string> ReadRequestBodyAsync(HttpRequest request)
    {
        if (!ShouldLogBody(request))
            return string.Empty;

        request.EnableBuffering();
        
        if (request.ContentLength is null or 0)
            return string.Empty;

        var buffer = new byte[Convert.ToInt32(request.ContentLength.Value)];
        var totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var read = await request.Body.ReadAsync(buffer.AsMemory(totalRead));
            if (read == 0) break;
            totalRead += read;
        }
        
        var body = System.Text.Encoding.UTF8.GetString(buffer, 0, totalRead);
        request.Body.Position = 0;
        return SanitizeJson(body);
    }

    private async Task<string> ReadResponseBodyAsync(MemoryStream stream)
    {
        stream.Position = 0;
        var body = await new StreamReader(stream).ReadToEndAsync();
        stream.Position = 0;
        return SanitizeJson(body);
    }

    private bool ShouldLogBody(HttpRequest request)
    {
        var contentType = request.ContentType?.ToLowerInvariant() ?? "";
        return contentType.Contains("json") || contentType.Contains("text") || contentType.Contains("form");
    }

    private string SanitizeJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return string.Empty;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var output = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true }))
            {
                WriteSanitized(writer, doc.RootElement);
            }
            return System.Text.Encoding.UTF8.GetString(output.WrittenSpan);
        }
        catch
        {
            return "[invalid json]";
        }
    }

    private void WriteSanitized(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var prop in element.EnumerateObject())
                {
                    var lowerName = prop.Name.ToLowerInvariant();
                    if (IsSensitive(lowerName))
                    {
                        writer.WriteString(prop.Name, "[REDACTED]");
                    }
                    else
                    {
                        writer.WritePropertyName(prop.Name);
                        WriteSanitized(writer, prop.Value);
                    }
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                    WriteSanitized(writer, item);
                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString() ?? "");
                break;
            case JsonValueKind.Number:
                if (element.TryGetInt64(out var longVal))
                    writer.WriteNumberValue(longVal);
                else if (element.TryGetDouble(out var doubleVal))
                    writer.WriteNumberValue(doubleVal);
                else
                    writer.WriteStringValue(element.GetRawText());
                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            case JsonValueKind.Null:
                writer.WriteNullValue();
                break;
            default:
                writer.WriteStringValue(element.GetRawText());
                break;
        }
    }

    private bool IsSensitive(string propertyName)
    {
        var sensitiveKeywords = new[]
        {
            "password", "secret", "token", "key", "authorization",
            "clientsecret", "client_secret", "x-client-secret",
            "x-actor-telegram-id", "x-actor-type",
            "creditcard", "cardnumber", "cvv", "pin"
        };
        return sensitiveKeywords.Any(k => propertyName.Contains(k));
    }

    private void LogRequest(HttpContext context, string body, DateTimeOffset startTime)
    {
        var logLevel = _configuration.GetValue("Logging:RequestResponse:Level", "Information");
        var level = Enum.TryParse<LogLevel>(logLevel, out var l) ? l : LogLevel.Information;

        _logger.Log(level,
            "HTTP {Method} {Path} {QueryString} | CorrelationId: {CorrelationId} | BotInstanceId: {BotInstanceId} | TelegramUserId: {TelegramUserId} | ActorType: {ActorType} | ClientIp: {ClientIp} | Timestamp: {Timestamp} | Body: {Body}",
            context.Request.Method,
            context.Request.Path,
            context.Request.QueryString,
            context.TraceIdentifier,
            context.User.FindFirst("bot_instance_id")?.Value ?? "unknown",
            context.User.FindFirst("actor_telegram_id")?.Value ?? "unknown",
            context.User.FindFirst("actor_type")?.Value ?? "unknown",
            GetClientIp(context),
            startTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
            string.IsNullOrWhiteSpace(body) ? "(empty)" : body);
    }

    private void LogResponse(HttpContext context, string body, long elapsedMs, DateTimeOffset startTime)
    {
        var logLevel = _configuration.GetValue("Logging:RequestResponse:Level", "Information");
        var level = Enum.TryParse<LogLevel>(logLevel, out var l) ? l : LogLevel.Information;

        _logger.Log(level,
            "HTTP {Method} {Path} => {StatusCode} | CorrelationId: {CorrelationId} | Duration: {Duration}ms | Timestamp: {Timestamp} | Body: {Body}",
            context.Request.Method,
            context.Request.Path,
            context.Response.StatusCode,
            context.TraceIdentifier,
            elapsedMs,
            startTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
            string.IsNullOrWhiteSpace(body) ? "(empty)" : body);
    }

    private static string GetClientIp(HttpContext context)
    {
        return context.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',')[0].Trim()
            ?? context.Connection.RemoteIpAddress?.ToString()
            ?? "unknown";
    }
}