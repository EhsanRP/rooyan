using MediatR;
using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Application.Common;

namespace RooyanEventHandler.Application.Behaviors;

/// <summary>
/// Wraps every command in a single database transaction so multi-step state
/// changes (invoice + reservation, payment approval chain…) are atomic
/// (spec §8.1: reservation operations must be concurrency-safe and transactional).
/// Queries run without an explicit transaction.
///
/// Retry interplay: the Npgsql retrying execution strategy rejects user-started
/// transactions, so the whole unit (begin → handler → commit / rollback) is
/// executed THROUGH <c>CreateExecutionStrategy()</c>. A transient failure then
/// replays the complete unit — never a partial one.
/// </summary>
/// <typeparam name="TRequest">Request type.</typeparam>
/// <typeparam name="TResponse">Response type.</typeparam>
public sealed class TransactionBehavior<TRequest, TResponse>(IAppDbContext db)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    /// <inheritdoc />
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        // Only write operations get a transaction.
        if (!IsCommand(typeof(TRequest)))
        {
            return await next(cancellationToken);
        }

        var strategy = db.Database.CreateExecutionStrategy();

        // EF Core 10 requires explicit state + verifySucceeded parameters.
        return await strategy.ExecuteAsync(
            next,
            static async (context, nextDelegate, ct) =>
            {
                await using var tx = await context.Database.BeginTransactionAsync(ct);
                try
                {
                    var response = await nextDelegate(ct);
                    await tx.CommitAsync(ct);
                    return response;
                }
                catch
                {
                    await tx.RollbackAsync(ct);
                    throw;
                }
            },
            verifySucceeded: null,
            cancellationToken);
    }

    /// <summary>Detects whether the request implements a command marker.</summary>
    /// <param name="type">Request CLR type.</param>
    /// <returns>True when the request is a write operation.</returns>
    private static bool IsCommand(Type type) =>
        type.GetInterfaces().Any(i =>
            i == typeof(ICommand) ||
            (i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>)));
}
