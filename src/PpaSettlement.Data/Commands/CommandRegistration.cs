using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace PpaSettlement.Data.Commands;

/// <summary>The commands' services, registered in one place.</summary>
public static class CommandRegistration
{
    /// <summary>
    /// Registers the four commands' handlers and validators, and the pipeline every command runs through: its
    /// validators first (<see cref="CommandValidationBehavior{TRequest,TResponse}"/>), then its tenant and transaction
    /// (<see cref="CommandTransactionBehavior{TRequest,TResponse}"/>). The caller registers
    /// <see cref="SettlementDbContext"/>, scoped, and sends each command in a scope of its own. The behaviours apply
    /// to every <see cref="ISettlementCommand"/> the container has a handler for. It registers
    /// <see cref="TimeProvider.System"/> when the caller has no <see cref="TimeProvider"/>. The seed job and the
    /// integration tests call it; no route does (rule R1).
    /// </summary>
    public static IServiceCollection AddSettlementCommands(this IServiceCollection services)
    {
        var assembly = typeof(CommandRegistration).Assembly;
        services.AddMediatR(config =>
        {
            config.RegisterServicesFromAssembly(assembly);
            config.AddOpenBehavior(typeof(CommandValidationBehavior<,>));
            config.AddOpenBehavior(typeof(CommandTransactionBehavior<,>));
        });
        services.AddValidatorsFromAssembly(assembly);
        // The settlement command stamps its run with this clock; a caller that registered its own keeps it.
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }
}
