using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;

namespace MemeApp.Local.Services;

// Experimental sessions. A configured test database stores only token hashes.
public sealed class LocalSessions
{
    private sealed record Session(string UserId, string SecurityStamp, DateTimeOffset Expires);
    private readonly ConcurrentDictionary<string, Session> _sessions = new();
    private readonly string? _connectionString;

    public LocalSessions(string? databasePath = null)
    {
        if (databasePath is null)
            return;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Sessions (
                TokenHash TEXT PRIMARY KEY NOT NULL, UserId TEXT NOT NULL, SecurityStamp TEXT NOT NULL, Expires INTEGER NOT NULL);
            """;
        command.ExecuteNonQuery();
    }

    public async Task<string> Issue(UserManager<IdentityUser> users, IdentityUser user)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var stamp = await users.GetSecurityStampAsync(user) ?? throw new InvalidOperationException("Missing security stamp.");
        Save(Hash(token), new(user.Id, stamp, DateTimeOffset.UtcNow.AddHours(1)));
        return token;
    }

    public async Task<string> Require(UserManager<IdentityUser> users, string token)
    {
        if (token is null || token.Length != 64 || Get(Hash(token)) is not { } session)
            throw new UnauthorizedAccessException("Authentication required.");
        if (session.Expires <= DateTimeOffset.UtcNow)
        {
            Delete(Hash(token));
            throw new UnauthorizedAccessException("Authentication required.");
        }
        var user = await users.FindByIdAsync(session.UserId);
        if (user is null || !await users.IsEmailConfirmedAsync(user) || await users.IsLockedOutAsync(user)
            || !StringComparer.Ordinal.Equals(await users.GetSecurityStampAsync(user), session.SecurityStamp))
            throw new UnauthorizedAccessException("Authentication required.");
        return user.Id;
    }

    public void Revoke(string token)
    {
        if (token is not null && token.Length == 64)
            Delete(Hash(token));
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private void Save(string hash, Session session)
    {
        if (_connectionString is null)
        {
            _sessions[hash] = session;
            return;
        }
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO Sessions (TokenHash, UserId, SecurityStamp, Expires) VALUES ($hash, $user, $stamp, $expires)";
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$user", session.UserId);
        command.Parameters.AddWithValue("$stamp", session.SecurityStamp);
        command.Parameters.AddWithValue("$expires", session.Expires.ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
    }

    private Session? Get(string hash)
    {
        if (_connectionString is null)
            return _sessions.GetValueOrDefault(hash);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT UserId, SecurityStamp, Expires FROM Sessions WHERE TokenHash = $hash";
        command.Parameters.AddWithValue("$hash", hash);
        using var reader = command.ExecuteReader();
        return reader.Read() ? new(reader.GetString(0), reader.GetString(1), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2))) : null;
    }

    private void Delete(string hash)
    {
        if (_connectionString is null)
        {
            _sessions.TryRemove(hash, out _);
            return;
        }
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Sessions WHERE TokenHash = $hash";
        command.Parameters.AddWithValue("$hash", hash);
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
