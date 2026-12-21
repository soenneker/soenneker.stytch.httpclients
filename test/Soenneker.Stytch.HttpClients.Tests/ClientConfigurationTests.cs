using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Utils.HttpClientCache;

namespace Soenneker.Stytch.HttpClients.Tests;

public sealed class ClientConfigurationTests
{
    [Test]
    public async Task CachedClientAndNewProviderUseIndependentSettings(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Stytch:ApiKey"] = "sample";

        await using var first = new StytchOpenApiHttpClient(cache, config);
        var original = await first.Get(cancellationToken);
        if (original.BaseAddress != new Uri("https://api.stytch.com"))
            throw new InvalidOperationException("Unexpected initial endpoint.");
        if (original.DefaultRequestHeaders.GetValues("Authorization").Single() != "Basic sample")
            throw new InvalidOperationException("Unexpected default header.");

        config["Stytch:ClientBaseUrl"] = "https://override.invalid/api/";
        config["Stytch:AuthHeaderName"] = "X-Example";
        config["Stytch:AuthHeaderValueTemplate"] = "key-{token}-{token}";
        if (!ReferenceEquals(original, await first.Get(cancellationToken)))
            throw new InvalidOperationException("The cached client changed.");

        await using var second = new StytchOpenApiHttpClient(cache, config);
        var client = await second.Get(cancellationToken);
        if (ReferenceEquals(original, client) || client.BaseAddress != new Uri("https://override.invalid/api/"))
            throw new InvalidOperationException("New provider did not use the configured endpoint.");
        if (client.DefaultRequestHeaders.GetValues("X-Example").Single() != "key-sample-sample")
            throw new InvalidOperationException("Custom token substitution failed.");
    }

    [Test]
    public async Task BasicHeaderPreservesUtf8AcrossBufferSizes(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        foreach (int length in new[] { 1, 251, 252, 253, 512 })
        {
            string token = new string('x', length) + "é";
            config["Stytch:ProjectId"] = "ü";
            config["Stytch:Secret"] = token;
            await using var provider = new StytchOpenApiHttpClient(cache, config);
            var client = await provider.Get(cancellationToken);
            string expected = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("ü:" + token));
            if (client.DefaultRequestHeaders.Authorization?.Parameter != expected)
                throw new InvalidOperationException("Incorrect Basic header encoding.");
        }
    }
}
