using System.Reflection;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace PpaSettlement.Data.Commands;

/// <summary>The commands' services, registered in one place.</summary>
public static class CommandRegistration
{
    /// <summary>
    /// Registers the four commands' handlers and validators, and the pipeline every command runs through: its
    /// validators first (<see cref="CommandValidationBehavior{TRequest,TResponse}"/>), then its tenant and transaction
    /// (<see cref="CommandTransactionBehavior{TRequest,TResponse}"/>). The caller registers
    /// <see cref="SettlementDbContext"/>, scoped, and sends each command in a scope of its own. The commands and
    /// validators of <paramref name="more"/> are registered too, with the same pipeline. Today the integration tests
    /// call it; no route does (rule R1).
    /// </summary>
    public static IServiceCollection AddSettlementCommands(this IServiceCollection services, params Assembly[] more)
    {
        Assembly[] assemblies = [typeof(CommandRegistration).Assembly, .. more];
        services.AddMediatR(config =>
        {
            config.RegisterServicesFromAssemblies(assemblies);
            config.AddOpenBehavior(typeof(CommandValidationBehavior<,>));
            config.AddOpenBehavior(typeof(CommandTransactionBehavior<,>));
        });
        services.AddValidatorsFromAssemblies(assemblies);
        return services;
    }
}
