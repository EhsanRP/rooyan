using RooyanEventHandler.Application.Abstractions;

namespace RooyanEventHandler.Infrastructure;

/// <summary>
/// Production clock implementation of <see cref="IDateTime"/>.
/// Registered once per host (Api and Worker) by <c>AddInfrastructure</c>.
/// </summary>
public sealed class UtcClock : IDateTime
{
    /// <inheritdoc />
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
