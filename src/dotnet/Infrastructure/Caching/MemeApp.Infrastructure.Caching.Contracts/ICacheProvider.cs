namespace MemeApp.Infrastructure.Caching.Contracts;

/// <summary>A typed cache. Read and remove are independent operations, not an atomic consume.</summary>
public interface ICacheProvider
{
    /// <summary>Returns the value, or default on a miss. Read value types as nullable (e.g. int?) to distinguish a miss from zero. Cache and deserialization failures propagate.</summary>
    Task<T?> GetAsync<T>(CacheKey key, CancellationToken cancellationToken = default);

    /// <summary>Stores or replaces a value with a non-sliding lifetime of at least one second.</summary>
    Task SetAsync<T>(
        CacheKey key,
        T value,
        TimeSpan lifetime,
        CancellationToken cancellationToken = default) where T : notnull;

    /// <summary>Removes the entry if present.</summary>
    Task RemoveAsync(CacheKey key, CancellationToken cancellationToken = default);
}
