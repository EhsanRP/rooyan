using RooyanEventHandler.Application.Abstractions;
using RooyanEventHandler.Contracts.Common;
using Mapster;

namespace RooyanEventHandler.Application.Mapping;

/// <summary>
/// Global Mapster configuration (compile-time-fast mapping). Kept minimal on
/// purpose: most handlers construct response records explicitly — explicit is
/// preferred over magic for money/status fields.
/// </summary>
public static class MappingConfig
{
    /// <summary>Registers all type adapter rules into a reusable config.</summary>
    /// <returns>Configured <see cref="TypeAdapterConfig"/>.</returns>
    public static TypeAdapterConfig Build()
    {
        var config = new TypeAdapterConfig();

        // PagedResult<T>: shape-preserving projection helper for list endpoints.
        config.NewConfig<PagedRequest, PagedRequest>().IgnoreNullValues(true);

        return config;
    }
}
