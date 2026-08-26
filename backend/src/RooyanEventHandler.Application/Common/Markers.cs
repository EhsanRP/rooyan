using MediatR;

namespace RooyanEventHandler.Application.Common;

/// <summary>A write operation returning a result of <typeparamref name="TResponse"/>.</summary>
/// <typeparam name="TResponse">Handler response type.</typeparam>
public interface ICommand<TResponse> : IRequest<TResponse>;

/// <summary>A write operation with no meaningful response (returns Unit).</summary>
public interface ICommand : IRequest;

/// <summary>A read-only operation returning <typeparamref name="TResponse"/>.</summary>
/// <typeparam name="TResponse">Query result type.</typeparam>
public interface IQuery<TResponse> : IRequest<TResponse>;

/// <summary>
/// Marks requests that require an active BotAdmin of the tenant. Authorization
/// itself is enforced inside handlers via <see cref="AdminGuard.EnsureBotAdmin"/>.
/// </summary>
public interface IAdminRequest;
