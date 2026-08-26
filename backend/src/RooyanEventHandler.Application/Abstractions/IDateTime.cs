namespace RooyanEventHandler.Application.Abstractions;

/// <summary>Clock abstraction so time-dependent rules are testable.</summary>
public interface IDateTime
{
    /// <summary>Current UTC moment.</summary>
    DateTimeOffset UtcNow { get; }
}

/// <summary>
/// Cache abstraction hiding the backing store (spec §19). First deployment uses
/// IMemoryCache behind <c>MemoryAppCache</c>; Redis can replace it later without
/// touching domain/application logic.
/// </summary>
/// <remarks>The cache is NEVER the source of truth for capacity, reservations,
/// invoices, payments, or confirmations.</remarks>
public interface IAppCache
{
    /// <summary>Tries to read a cached value.</summary>
    /// <typeparam name="T">Cached value type.</typeparam>
    /// <param name="key">Cache key.</param>
    /// <param name="value">The cached value when present.</param>
    /// <returns>True on cache hit.</returns>
    bool TryGet<T>(string key, out T? value);

    /// <summary>Writes a value with an absolute lifetime.</summary>
    /// <typeparam name="T">Cached value type.</typeparam>
    /// <param name="key">Cache key.</param>
    /// <param name="value">Value to cache.</param>
    /// <param name="absoluteExpirationRelativeToNow">Lifetime.</param>
    void Set<T>(string key, T value, TimeSpan absoluteExpirationRelativeToNow);

    /// <summary>Removes a key (cache-aside invalidation after writes).</summary>
    /// <param name="key">Cache key.</param>
    void Remove(string key);
}
