namespace PpaSettlement.Api.Infrastructure.Vault;

/// <summary>
/// Says once, at start-up, whether the vault's demonstration value reached the app, and never the value. App Service
/// resolves the Key Vault reference in the app setting <c>Demo__VaultValue</c> with the app's managed identity and
/// gives the app the value as <see cref="Key"/>; while it cannot, it gives the app the reference's own text instead.
/// The value is a demonstration: the service needs no secret, and nothing else reads it. No route or response carries
/// the value or whether it resolved.
/// </summary>
public sealed class VaultValueCheck(IConfiguration configuration, ILogger<VaultValueCheck> logger) : IHostedService
{
    /// <summary>The configuration key of the value; the app setting <c>Demo__VaultValue</c>.</summary>
    public const string Key = "Demo:VaultValue";

    /// <summary>How the reference's text begins: the app is given that text while the reference cannot resolve.</summary>
    public const string ReferencePrefix = "@Microsoft.KeyVault(";

    /// <summary>The line logged when the value resolved.</summary>
    public const string ResolvedMessage = "The vault's demonstration value resolved.";

    /// <summary>The line logged when the setting holds the reference's own text: App Service could not resolve it.</summary>
    public const string UnresolvedMessage = "The vault's demonstration value did not resolve.";

    /// <summary>The line logged when the setting is absent or empty, as outside App Service.</summary>
    public const string NotSetMessage = "The vault's demonstration value is not set.";

    /// <summary>Reads the setting and logs which of the three it is, one line, with no part of the setting in it.</summary>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var value = configuration[Key];
        if (string.IsNullOrWhiteSpace(value))
        {
            logger.LogInformation(NotSetMessage);
        }
        else if (value.TrimStart().StartsWith(ReferencePrefix, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning(UnresolvedMessage);
        }
        else
        {
            logger.LogInformation(ResolvedMessage);
        }

        return Task.CompletedTask;
    }

    /// <summary>Nothing to stop.</summary>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
