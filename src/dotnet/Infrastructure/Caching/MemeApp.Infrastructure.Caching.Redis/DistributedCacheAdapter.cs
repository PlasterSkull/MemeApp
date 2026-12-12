using System.Text.Json;
using MemeApp.Infrastructure.Caching.Contracts;
using Microsoft.Extensions.Caching.Distributed;

namespace MemeApp.Infrastructure.Caching.Redis;

internal sealed class DistributedCacheAdapter(IDistributedCache _cache) : ICacheProvider
{
    public async Task<T?> GetAsync<T>(CacheKey key, CancellationToken cancellationToken)
    {
        var bytes = await _cache
            .GetAsync(ToStorageKey(key), cancellationToken)
            .ConfigureAwait(false);
        if (bytes is null)
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(bytes) ?? throw new JsonException("Cached value cannot be null.");
    }

    public Task SetAsync<T>(
        CacheKey key,
        T value,
        TimeSpan lifetime,
        CancellationToken cancellationToken) where T : notnull
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lifetime, TimeSpan.FromSeconds(1));

        var options = new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = lifetime,
        };
        cancellationToken.ThrowIfCancellationRequested();
        return _cache.SetAsync(
            ToStorageKey(key),
            JsonSerializer.SerializeToUtf8Bytes(value),
            options,
            cancellationToken);
    }

    public Task RemoveAsync(CacheKey key, CancellationToken cancellationToken)
    {
        return _cache.RemoveAsync(ToStorageKey(key), cancellationToken);
    }

    private static string ToStorageKey(CacheKey key) => $"{key.Scope}:{key.Value}";
}
