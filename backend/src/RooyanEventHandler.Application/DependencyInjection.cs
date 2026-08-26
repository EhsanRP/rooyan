using System.Reflection;
using FluentValidation;
using Mapster;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using RooyanEventHandler.Application.Behaviors;
using RooyanEventHandler.Application.Mapping;

namespace RooyanEventHandler.Application;

/// <summary>DI registration for the Application layer.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds MediatR (commands/queries/handlers), FluentValidation validators +
    /// pipeline behaviors, and Mapster to the container.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <returns>The same collection for chaining.</returns>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        var assembly = Assembly.GetExecutingAssembly();

        services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(assembly));

        // FluentValidation: auto-register all validators found in this assembly.
        services.AddValidatorsFromAssembly(assembly);

        // Pipeline order: validation → logging → transaction.
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(TransactionBehavior<,>));

        services.AddSingleton(MappingConfig.Build());
        services.AddMapster();

        return services;
    }
}
