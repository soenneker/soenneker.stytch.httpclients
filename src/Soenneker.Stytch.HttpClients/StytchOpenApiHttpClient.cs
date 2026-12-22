using System;
using System.Buffers;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Dtos.HttpClientOptions;
using Soenneker.Extensions.Configuration;
using Soenneker.Stytch.HttpClients.Abstract;
using Soenneker.Utils.HttpClientCache.Abstract;

namespace Soenneker.Stytch.HttpClients;

/// <inheritdoc cref="IStytchOpenApiHttpClient" />
public sealed class StytchOpenApiHttpClient : IStytchOpenApiHttpClient
{
    private readonly IHttpClientCache _httpClientCache;
    private readonly IConfiguration _config;
    private string? _cacheKey;

    private static readonly Uri _prodBaseAddress = new("https://api.stytch.com");

    public StytchOpenApiHttpClient(IHttpClientCache httpClientCache, IConfiguration config)
    {
        _httpClientCache = httpClientCache;
        _config = config;
    }

    public ValueTask<HttpClient> Get(CancellationToken cancellationToken = default)
    {
        return _httpClientCache.Get(Volatile.Read(ref _cacheKey) ?? InitializeCacheKey(), _config, static config =>
        {
            string? baseUrl = config["Stytch:ClientBaseUrl"];
            string authHeaderName = config["Stytch:AuthHeaderName"] ?? "Authorization";
            string? projectId = config["Stytch:ProjectId"];
            string? secret = config["Stytch:Secret"];
            string authHeaderValue;

            if (!string.IsNullOrWhiteSpace(projectId) && !string.IsNullOrWhiteSpace(secret))
            {
                authHeaderValue = CreateBasicHeader(projectId, secret);
            }
            else
            {
                var apiKey = config.GetStringStrict("Stytch:ApiKey");
                string? template = config["Stytch:AuthHeaderValueTemplate"];
                authHeaderValue = template is null ? "Basic " + apiKey : template.Replace("{token}", apiKey, StringComparison.Ordinal);
            }

            return new HttpClientOptions
            {
                BaseAddress = baseUrl is null ? _prodBaseAddress : new Uri(baseUrl),
                DefaultRequestHeaders = new Dictionary<string, string>
                {
                    {authHeaderName, authHeaderValue},
                }
            };
        }, cancellationToken);
    }

    private static string CreateBasicHeader(string user, string password)
    {
        const string prefix = "Basic ";
        int count = checked(Encoding.UTF8.GetByteCount(user) + 1 + Encoding.UTF8.GetByteCount(password));
        int length = checked(prefix.Length + (count + 2) / 3 * 4);
        return string.Create(length, (user, password, count), static (destination, state) =>
        {
            prefix.AsSpan().CopyTo(destination);
            byte[]? rented = null;
            Span<byte> bytes = state.count <= 256
                ? stackalloc byte[state.count]
                : (rented = ArrayPool<byte>.Shared.Rent(state.count)).AsSpan(0, state.count);
            try
            {
                int offset = Encoding.UTF8.GetBytes(state.user, bytes);
                bytes[offset++] = (byte)':';
                Encoding.UTF8.GetBytes(state.password, bytes[offset..]);
                Convert.TryToBase64Chars(bytes, destination[prefix.Length..], out _);
            }
            finally
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
                if (rented is not null)
                    ArrayPool<byte>.Shared.Return(rented);
            }
        });
    }

    private string InitializeCacheKey()
    {
        Span<byte> bytes = stackalloc byte[16];
        Guid.NewGuid().TryWriteBytes(bytes);
        string key = System.Buffers.Text.Base64Url.EncodeToString(bytes);
        return Interlocked.CompareExchange(ref _cacheKey, key, null) ?? key;
    }

    public void Dispose()
    {
        if (Volatile.Read(ref _cacheKey) is { } key)
            _httpClientCache.RemoveSync(key);
    }

    public ValueTask DisposeAsync()
    {
        return Volatile.Read(ref _cacheKey) is { } key ? _httpClientCache.Remove(key) : default;
    }
}
