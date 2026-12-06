using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using MemeApp.Accounts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;

namespace MemeApp.AccountMail.Queue;

// Prototype only: one consumer per database, guarded by an exclusive local lock.
public sealed class AccountMailQueue : IDisposable
{
    private const int MaxAttempts = 3;
    private readonly string _connectionString;
    private readonly IDataProtector _protector;
    private readonly byte[] _fingerprintKey;
    private readonly FileStream _consumerLock;
    private readonly SemaphoreSlim _processLock = new(1, 1);

    public AccountMailQueue(string databasePath, string keyDirectory)
    {
        if (!Path.IsPathFullyQualified(databasePath) || !Path.IsPathFullyQualified(keyDirectory))
            throw new ArgumentException("Queue and key paths must be absolute.");
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
        _consumerLock = new FileStream(databasePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            _protector = DataProtectionProvider.Create(new DirectoryInfo(keyDirectory),
                builder => builder.SetApplicationName("MemeApp.AccountMail.Queue"))
                .CreateProtector("AccountMailQueue.Payload.v1");
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS MailQueue (
                    Id TEXT PRIMARY KEY, Payload TEXT, Attempts INTEGER NOT NULL,
                    NextAttempt INTEGER NOT NULL, State INTEGER NOT NULL, Fingerprint BLOB NOT NULL
                );
                CREATE TABLE IF NOT EXISTS QueueMetadata (Id INTEGER PRIMARY KEY, ProtectedKey TEXT NOT NULL);
                """;
            command.ExecuteNonQuery();
            using var keyCommand = connection.CreateCommand();
            keyCommand.CommandText = "SELECT ProtectedKey FROM QueueMetadata WHERE Id = 1";
            var storedKey = (string?)keyCommand.ExecuteScalar();
            if (storedKey is null)
            {
                _fingerprintKey = RandomNumberGenerator.GetBytes(32);
                keyCommand.CommandText = "INSERT INTO QueueMetadata VALUES (1, $key)";
                keyCommand.Parameters.AddWithValue("$key", _protector.Protect(Convert.ToBase64String(_fingerprintKey)));
                keyCommand.ExecuteNonQuery();
            }
            else
                _fingerprintKey = Convert.FromBase64String(_protector.Unprotect(storedKey));

            // Only recover abandoned attempts at startup, while holding the exclusive process lock.
            using var recover = connection.CreateCommand();
            recover.CommandText = "UPDATE MailQueue SET State = 2, Payload = NULL WHERE State = 0 AND Attempts >= 3";
            recover.ExecuteNonQuery();
        }
        catch
        {
            _consumerLock.Dispose();
            throw;
        }
    }

    // The caller must reuse the same random operation ID for retries of the same enqueue.
    public void Enqueue(Guid operationId, bool passwordReset, string address, string userId, string token)
    {
        if (operationId == Guid.Empty || string.IsNullOrWhiteSpace(address) || string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(token))
            throw new ArgumentException("Invalid queue item.");
        var serialized = JsonSerializer.Serialize(new Payload(passwordReset, address, userId, token));
        var fingerprint = HMACSHA256.HashData(_fingerprintKey, Encoding.UTF8.GetBytes(serialized));
        var payload = _protector.Protect(serialized);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT OR IGNORE INTO MailQueue VALUES ($id, $payload, 0, 0, 0, $fingerprint)";
        command.Parameters.AddWithValue("$id", operationId.ToString("D"));
        command.Parameters.AddWithValue("$payload", payload);
        command.Parameters.AddWithValue("$fingerprint", fingerprint);
        command.ExecuteNonQuery();
        command.CommandText = "SELECT Fingerprint FROM MailQueue WHERE Id = $id";
        var existing = (byte[])command.ExecuteScalar()!;
        if (!CryptographicOperations.FixedTimeEquals(existing, fingerprint))
            throw new InvalidOperationException("Queue operation ID is already associated with a different message.");
        transaction.Commit();
    }

    // Processes at most one due item. Every started attempt, including a crash, consumes the retry budget.
    public async Task<bool> ProcessOne(IAccountMailSender sender, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await _processLock.WaitAsync(cancellationToken);
        try
        {
            return await ProcessOneCore(sender, now, cancellationToken);
        }
        finally
        {
            _processLock.Release();
        }
    }

    private async Task<bool> ProcessOneCore(IAccountMailSender sender, DateTimeOffset now, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string id;
        string encrypted;
        int attempts;
        using (var connection = Open())
        using (var transaction = connection.BeginTransaction())
        {
            using var select = connection.CreateCommand();
            select.Transaction = transaction;
            select.CommandText = "SELECT Id, Payload, Attempts FROM MailQueue WHERE State = 0 AND NextAttempt <= $now ORDER BY rowid LIMIT 1";
            select.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
            using (var reader = select.ExecuteReader())
            {
                if (!reader.Read())
                    return false;
                id = reader.GetString(0);
                encrypted = reader.GetString(1);
                attempts = reader.GetInt32(2) + 1;
            }
            using var claim = connection.CreateCommand();
            claim.Transaction = transaction;
            // Schedule recovery before sending so a process crash cannot reset the retry budget.
            claim.CommandText = "UPDATE MailQueue SET Attempts = $attempts, NextAttempt = $next, State = $state, Payload = CASE WHEN $state = 2 THEN NULL ELSE Payload END WHERE Id = $id";
            claim.Parameters.AddWithValue("$attempts", attempts);
            claim.Parameters.AddWithValue("$next", now.AddMinutes(1 << (attempts - 1)).ToUnixTimeSeconds());
            // Retain payload during the final send; recovery marks exhausted items below.
            claim.Parameters.AddWithValue("$state", 0);
            claim.Parameters.AddWithValue("$id", id);
            claim.ExecuteNonQuery();
            transaction.Commit();
        }
        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(encrypted))!;
            if (payload.PasswordReset)
                await sender.SendPasswordReset(payload.Address, payload.UserId, payload.Token, cancellationToken);
            else
                await sender.SendConfirmation(payload.Address, payload.UserId, payload.Token, cancellationToken);
            SetTerminal(id, 1);
        }
        catch
        {
            if (attempts >= MaxAttempts)
                SetTerminal(id, 2);
            if (cancellationToken.IsCancellationRequested)
                throw new OperationCanceledException(cancellationToken);
            // Never propagate provider/decryption exceptions: they may contain credentials.
        }
        return true;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private void SetTerminal(string id, int state)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE MailQueue SET State = $state, Payload = NULL WHERE Id = $id";
        command.Parameters.AddWithValue("$state", state);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_fingerprintKey);
        _consumerLock.Dispose();
    }

    private sealed record Payload(bool PasswordReset, string Address, string UserId, string Token);
}
