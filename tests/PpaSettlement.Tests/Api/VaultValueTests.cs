using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using PpaSettlement.Api.Infrastructure.Vault;

namespace PpaSettlement.Tests.Api;

/// <summary>
/// At start-up the API logs one line saying whether the vault's demonstration value resolved, and never the value or
/// the setting's text: not in any log line, not in <c>/health</c>'s answer.
/// </summary>
[Trait("Kind", "unit")]
public sealed class VaultValueTests
{
    private static readonly string Category = typeof(VaultValueCheck).FullName!;

    /// <summary>With the value resolved, the start-up line says so, at Information, and no line holds the value.</summary>
    [Fact]
    public async Task ResolvedValueLoggedAsResolvedNeverShown()
    {
        const string value = "vault-value-5e1b8d0c";
        await using var api = new ApiHost();
        var health = await StartAndReadHealthAsync(api, value);

        AssertShownNowhere(api, health, value);
        var line = Assert.Single(api.Log.Entries, e => e.Category == Category);
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal(VaultValueCheck.ResolvedMessage, line.Message);
    }

    /// <summary>
    /// With the reference's own text, which App Service gives the app while it cannot resolve the reference, the
    /// start-up line says it did not resolve, at Warning, and no line holds the reference's text.
    /// </summary>
    [Fact]
    public async Task UnresolvedReferenceLoggedAsUnresolvedNeverShown()
    {
        const string vault = "kv-example-3c7d";
        const string reference = "@Microsoft.KeyVault(VaultName=" + vault + ";SecretName=demo-value)";
        await using var api = new ApiHost();
        var health = await StartAndReadHealthAsync(api, reference);

        AssertShownNowhere(api, health, reference);
        AssertShownNowhere(api, health, vault);
        var line = Assert.Single(api.Log.Entries, e => e.Category == Category);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal(VaultValueCheck.UnresolvedMessage, line.Message);
    }

    /// <summary>With no setting, as outside App Service, the start-up line says it is not set, at Information.</summary>
    [Fact]
    public async Task AbsentValueLoggedAsNotSet()
    {
        await using var api = new ApiHost();
        await StartAndReadHealthAsync(api, value: null);

        var line = Assert.Single(api.Log.Entries, e => e.Category == Category);
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal(VaultValueCheck.NotSetMessage, line.Message);
    }

    /// <summary>
    /// Starts the API with the setting given (the test host's empty one for <see langword="null"/>), calls
    /// <c>/health</c> and returns its body. The start-up line is in <paramref name="api"/>'s log, which a host derived
    /// from it shares; disposing <paramref name="api"/> disposes that host too.
    /// </summary>
    private static async Task<string> StartAndReadHealthAsync(ApiHost api, string? value)
    {
        var cancel = TestContext.Current.CancellationToken;
        var host = value is null
            ? api
            : api.WithWebHostBuilder(builder => builder.UseSetting(VaultValueCheck.Key, value));
        using var client = host.CreateClient();
        using var health = await client.GetAsync("/health", cancel);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        return await health.Content.ReadAsStringAsync(cancel);
    }

    /// <summary>No log line and no part of <c>/health</c>'s answer holds the text, or says whether it resolved.</summary>
    private static void AssertShownNowhere(ApiHost api, string health, string text)
    {
        var leaks = api.Log.Entries.Where(e => e.Message.Contains(text, StringComparison.Ordinal)).ToList();
        Assert.True(leaks.Count == 0, "a log line holds the setting's text: " + string.Join(" | ", leaks.Select(e => e.Category)));
        Assert.DoesNotContain(text, health, StringComparison.Ordinal);
        Assert.DoesNotContain("resolve", health, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("vault", health, StringComparison.OrdinalIgnoreCase);
    }
}
