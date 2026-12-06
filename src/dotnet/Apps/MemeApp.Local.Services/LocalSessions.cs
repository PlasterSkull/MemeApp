using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;

namespace MemeApp.Local.Services;

// Experimental in-memory sessions: restart invalidates every token.
public sealed class LocalSessions
{
    private sealed record Session(string UserId, string SecurityStamp, DateTimeOffset Expires);
    private readonly ConcurrentDictionary<string, Session> _sessions = new();

    public async Task<string> Issue(UserManager<IdentityUser> users, IdentityUser user)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var stamp = await users.GetSecurityStampAsync(user) ?? throw new InvalidOperationException("Missing security stamp.");
        _sessions[Hash(token)] = new(user.Id, stamp, DateTimeOffset.UtcNow.AddHours(1));
        return token;
    }

    public async Task<string> Require(UserManager<IdentityUser> users, string token)
    {
        if (token is null || token.Length != 64 || !_sessions.TryGetValue(Hash(token), out var session))
            throw new UnauthorizedAccessException("Authentication required.");
        if (session.Expires <= DateTimeOffset.UtcNow)
        {
            _sessions.TryRemove(Hash(token), out _);
            throw new UnauthorizedAccessException("Authentication required.");
        }
        var user = await users.FindByIdAsync(session.UserId);
        if (user is null || !await users.IsEmailConfirmedAsync(user)
            || !StringComparer.Ordinal.Equals(await users.GetSecurityStampAsync(user), session.SecurityStamp))
            throw new UnauthorizedAccessException("Authentication required.");
        return user.Id;
    }

    public void Revoke(string token)
    {
        if (token is not null && token.Length == 64)
            _sessions.TryRemove(Hash(token), out _);
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
