namespace MemeApp.Infrastructure.Caching.Contracts;

/// <summary>A cache key within a caller-defined scope. Do not include secrets in keys.</summary>
public sealed record CacheKey
{
    public CacheKey(string scope, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (scope.Contains(':'))
        {
            throw new ArgumentException("Cache key scope cannot contain ':'.", nameof(scope));
        }

        Scope = scope;
        Value = value;
    }

    public string Scope { get; }
    public string Value { get; }

    public override string ToString() => nameof(CacheKey);
}
