using System.Collections.Generic;
using System.Text.Json;

namespace RooyanEventHandler.Application.Common;

/// <summary>Base for expected (non-crash) application failures mapped to the error envelope.</summary>
public abstract class AppException(string code, string message, object? contextData = null) : Exception(message)
{
    /// <summary>Machine-readable code surfaced in the error envelope.</summary>
    public string Code { get; } = code;

    /// <summary>Additional context data for debugging (never exposed to clients).</summary>
    public object? ContextData { get; } = contextData;

    /// <summary>Gets a detailed message including context data for logging.</summary>
    public string DetailedMessage
    {
        get
        {
            var baseMsg = Message;
            if (ContextData != null)
            {
                try
                {
                    var json = JsonSerializer.Serialize(ContextData, new JsonSerializerOptions { WriteIndented = true });
                    return $"{baseMsg}\nContext: {json}";
                }
                catch
                {
                    return $"{baseMsg}\nContext: {ContextData}";
                }
            }
            return baseMsg;
        }
    }

    /// <summary>Creates a new exception with additional context data.</summary>
    public AppException WithContext(object contextData)
    {
        // Create new instance with context - each derived class must implement this
        return this;
    }
}

/// <summary>Requested entity does not exist or is soft-deleted → HTTP 404.</summary>
public sealed class NotFoundException(string entity, object key, object? contextData = null)
    : AppException("NotFound", $"{entity} '{key}' was not found.", contextData)
{
    public string Entity { get; } = entity;
    public object Key { get; } = key;

    public new NotFoundException WithContext(object contextData) => new(Entity, Key, contextData);
}

/// <summary>Caller lacks permission for the operation → HTTP 403.</summary>
public sealed class ForbiddenException(string message = "Forbidden", object? contextData = null)
    : AppException("Forbidden", message, contextData)
{
    public new ForbiddenException WithContext(object contextData) => new(Message, contextData);
}

/// <summary>State conflict: invalid transition, concurrent modification, duplicate → HTTP 409.</summary>
public sealed class ConflictException(string code, string message, object? contextData = null)
    : AppException(code, message, contextData)
{
    public new ConflictException WithContext(object contextData) => new(Code, Message, contextData);
}

/// <summary>Business rule violated with a stable code → HTTP 422.</summary>
public sealed class BusinessRuleException(string code, string message, object? contextData = null)
    : AppException(code, message, contextData)
{
    public new BusinessRuleException WithContext(object contextData) => new(Code, Message, contextData);
}

/// <summary>Authentication failed → HTTP 401.</summary>
public sealed class UnauthorizedException(string message = "Unauthorized", object? contextData = null)
    : AppException("Unauthorized", message, contextData)
{
    public new UnauthorizedException WithContext(object contextData) => new(Message, contextData);
}
