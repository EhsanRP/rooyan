using Microsoft.Extensions.Caching.Memory;
using RooyanEventHandler.Application.Abstractions;

namespace RooyanEventHandler.Infrastructure.Caching;

/// <summary>
/// IMemoryCache-backed implementation of <see cref="IAppCache"/> (spec §19).
/// Swap for a Redis implementation behind the same interface later.
/// </summary>
public sealed class MemoryAppCache(IMemoryCache memoryCache) : IAppCache
{
    /// <inheritdoc />
    public bool TryGet<T>(string key, out T? value)
    {
        if (memoryCache.TryGetValue(key, out var boxed) && boxed is T typed)
        {
            value = typed;
            return true;
        }

        value = default;
        return false;
    }

    /// <inheritdoc />
    public void Set<T>(string key, T value, TimeSpan absoluteExpirationRelativeToNow)
        => memoryCache.Set(key, value, absoluteExpirationRelativeToNow);

    /// <inheritdoc />
    public void Remove(string key) => memoryCache.Remove(key);
}

/// <summary>Standard cache-key builders so invalidation stays consistent across handlers.</summary>
public static class CacheKeys
{
    /// <summary>Active event list per tenant.</summary>
    public static string ActiveEvents(Guid botInstanceId) => $"bot:{botInstanceId}:events:active";

    /// <summary>Event detail per tenant.</summary>
    public static string EventDetail(Guid botInstanceId, Guid eventId) => $"bot:{botInstanceId}:event:{eventId}";

    /// <summary>Payment methods per tenant.</summary>
    public static string PaymentMethods(Guid botInstanceId) => $"bot:{botInstanceId}:payment-methods";

    /// <summary>Contact methods per tenant.</summary>
    public static string ContactMethods(Guid botInstanceId) => $"bot:{botInstanceId}:contact-methods";
}
