namespace RooyanEventHandler.Application.Common;

/// <summary>Base for expected (non-crash) application failures mapped to the error envelope.</summary>
public abstract class AppException(string code, string message) : Exception(message)
{
    /// <summary>Machine-readable code surfaced in the error envelope.</summary>
    public string Code { get; } = code;
}

/// <summary>Requested entity does not exist or is soft-deleted → HTTP 404.</summary>
public sealed class NotFoundException(string entity, object key)
    : AppException("NotFound", $"{entity} '{key}' was not found.");

/// <summary>Caller lacks permission for the operation → HTTP 403.</summary>
public sealed class ForbiddenException(string message = "Forbidden")
    : AppException("Forbidden", message);

/// <summary>State conflict: invalid transition, concurrent modification, duplicate → HTTP 409.</summary>
public sealed class ConflictException(string code, string message) : AppException(code, message);

/// <summary>Business rule violated with a stable code → HTTP 422.</summary>
public sealed class BusinessRuleException(string code, string message) : AppException(code, message);

/// <summary>Authentication failed → HTTP 401.</summary>
public sealed class UnauthorizedException(string message = "Unauthorized")
    : AppException("Unauthorized", message);
