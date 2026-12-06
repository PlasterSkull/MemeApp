using System.Security.Cryptography;
using System.Text;

namespace MemeApp.Local.Services;

// Test-only, per-process defense in depth; not a distributed or per-IP abuse control.
internal sealed class TestAuthRateLimiter
{
    private sealed record Window(DateTimeOffset Started, int Count);
    private readonly object _gate = new();
    private readonly Dictionary<string, Window> _windows = new(StringComparer.Ordinal);
    private Window _global = new(DateTimeOffset.UtcNow, 0);

    public void Check(string category, string? identifier)
    {
        var value = (identifier ?? "").Trim().ToUpperInvariant();
        if (value.Length > 512)
            throw new ArgumentException("Account identifier is too long.");
        var key = category + ":" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            if (now - _global.Started >= TimeSpan.FromMinutes(1))
                _global = new(now, 0);
            if (_global.Count >= 100)
                throw new InvalidOperationException("Too many authentication requests.");
            _global = _global with { Count = _global.Count + 1 };
            if (_windows.Count >= 5000)
            {
                foreach (var expired in _windows.Where(x => now - x.Value.Started >= TimeSpan.FromMinutes(1)).Select(x => x.Key).ToArray())
                    _windows.Remove(expired);
                if (_windows.Count >= 5000 && !_windows.ContainsKey(key))
                    throw new InvalidOperationException("Too many authentication requests.");
            }
            if (!_windows.TryGetValue(key, out var current) || now - current.Started >= TimeSpan.FromMinutes(1))
                current = new(now, 0);
            if (current.Count >= 8)
                throw new InvalidOperationException("Too many authentication requests.");
            _windows[key] = current with { Count = current.Count + 1 };
        }
    }
}
