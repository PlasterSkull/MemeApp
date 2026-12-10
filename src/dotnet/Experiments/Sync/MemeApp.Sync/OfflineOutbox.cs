using Microsoft.Data.Sqlite;

namespace MemeApp.Sync;

// A prototype journal, not yet a complete replica or an authorization boundary.
// The caller must choose a private database path per server account and device.
public sealed class OfflineOutbox : IDisposable
{
    private readonly SqliteConnection _connection;

    public OfflineOutbox(string path, string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try
        {
            _connection.Open();
            Execute("PRAGMA foreign_keys = ON;");
            Execute("""
                CREATE TABLE IF NOT EXISTS Owner (Id TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS Operations (
                    Id TEXT PRIMARY KEY NOT NULL, ItemId TEXT NOT NULL, BaseRevision INTEGER NOT NULL,
                    BaseValue TEXT NOT NULL, LocalValue TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS OperationIds (Id TEXT PRIMARY KEY NOT NULL);
                CREATE TABLE IF NOT EXISTS Conflicts (
                    OperationId TEXT PRIMARY KEY NOT NULL, ItemId TEXT NOT NULL, RemoteRevision INTEGER NOT NULL,
                    BaseValue TEXT NOT NULL, LocalValue TEXT NOT NULL, RemoteValue TEXT NOT NULL, ResolutionId TEXT);
                """);
            using var transaction = _connection.BeginTransaction();
            Execute(transaction, "INSERT OR IGNORE INTO OperationIds SELECT Id FROM Operations");
            Execute(transaction, "INSERT OR IGNORE INTO OperationIds SELECT OperationId FROM Conflicts");
            Execute(transaction, "INSERT OR IGNORE INTO OperationIds SELECT ResolutionId FROM Conflicts WHERE ResolutionId IS NOT NULL");
            using var lookup = _connection.CreateCommand();
            lookup.Transaction = transaction;
            lookup.CommandText = "SELECT Id FROM Owner LIMIT 1";
            var existing = (string?)lookup.ExecuteScalar();
            if (existing is null)
                Execute(transaction, "INSERT INTO Owner (Id) VALUES ($owner)", ("$owner", accountId));
            else if (!StringComparer.Ordinal.Equals(existing, accountId))
                throw new InvalidOperationException("The offline journal belongs to another account.");
            transaction.Commit();
        }
        catch
        {
            _connection.Dispose();
            throw;
        }
    }

    public void Enqueue(OfflineOperation operation)
    {
        Validate(operation);
        using var tx = _connection.BeginTransaction();
        Insert(tx, operation);
        tx.Commit();
    }

    public OfflineOperation[] Pending()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT Id, ItemId, BaseRevision, BaseValue, LocalValue FROM Operations ORDER BY rowid";
        using var reader = command.ExecuteReader();
        var result = new List<OfflineOperation>();
        while (reader.Read())
            result.Add(new(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetInt64(2), reader.GetString(3), reader.GetString(4)));
        return result.ToArray();
    }

    // Call only after a durable, idempotent server acknowledgement.
    public void Acknowledge(Guid operationId)
    {
        using var tx = _connection.BeginTransaction();
        Execute(tx, "DELETE FROM Operations WHERE Id = $id", ("$id", operationId.ToString("D")));
        tx.Commit();
    }

    // Record the rejected edit and remove its queued submission in one transaction.
    public void RecordConflict(Guid operationId, long remoteRevision, string remoteValue)
    {
        ArgumentNullException.ThrowIfNull(remoteValue);
        if (remoteRevision < 0)
            throw new ArgumentOutOfRangeException(nameof(remoteRevision));
        using var tx = _connection.BeginTransaction();
        var id = operationId.ToString("D");
        var inserted = Execute(tx, """
            INSERT INTO Conflicts (OperationId, ItemId, RemoteRevision, BaseValue, LocalValue, RemoteValue)
            SELECT Id, ItemId, $revision, BaseValue, LocalValue, $remote FROM Operations WHERE Id = $id
            """, ("$revision", remoteRevision), ("$remote", remoteValue), ("$id", id));
        if (inserted != 1)
            throw new InvalidOperationException("Pending operation not found.");
        Execute(tx, "DELETE FROM Operations WHERE Id = $id", ("$id", id));
        tx.Commit();
    }

    public OfflineConflict[] Conflicts()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT OperationId, ItemId, RemoteRevision, BaseValue, LocalValue, RemoteValue, ResolutionId FROM Conflicts ORDER BY rowid";
        using var reader = command.ExecuteReader();
        var result = new List<OfflineConflict>();
        while (reader.Read())
            result.Add(new(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetInt64(2),
                reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.IsDBNull(6) ? null : Guid.Parse(reader.GetString(6))));
        return result.ToArray();
    }

    // Keep conflict versions for audit even after queuing a resolution.
    public void Resolve(Guid conflictId, Guid resolutionId, string chosenValue)
    {
        ArgumentNullException.ThrowIfNull(chosenValue);
        if (resolutionId == Guid.Empty)
            throw new ArgumentException("Resolution id is required.", nameof(resolutionId));
        using var tx = _connection.BeginTransaction();
        using var command = Command(tx, "SELECT ItemId, RemoteRevision, RemoteValue FROM Conflicts WHERE OperationId = $id AND ResolutionId IS NULL",
            ("$id", conflictId.ToString("D")));
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            throw new InvalidOperationException("Unresolved conflict not found.");
        var operation = new OfflineOperation(resolutionId, Guid.Parse(reader.GetString(0)), reader.GetInt64(1), reader.GetString(2), chosenValue);
        reader.Close();
        Insert(tx, operation);
        Execute(tx, "UPDATE Conflicts SET ResolutionId = $resolution WHERE OperationId = $id AND ResolutionId IS NULL",
            ("$resolution", resolutionId.ToString("D")), ("$id", conflictId.ToString("D")));
        tx.Commit();
    }

    private static void Validate(OfflineOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(operation.BaseValue);
        ArgumentNullException.ThrowIfNull(operation.LocalValue);
        if (operation.Id == Guid.Empty || operation.ItemId == Guid.Empty || operation.BaseRevision < 0)
            throw new ArgumentException("Invalid offline operation.", nameof(operation));
    }

    private void Insert(SqliteTransaction tx, OfflineOperation operation)
    {
        Validate(operation);
        Execute(tx, "INSERT INTO OperationIds (Id) VALUES ($id)", ("$id", operation.Id.ToString("D")));
        Execute(tx, "INSERT INTO Operations (Id, ItemId, BaseRevision, BaseValue, LocalValue) VALUES ($id, $item, $revision, $base, $local)",
            ("$id", operation.Id.ToString("D")), ("$item", operation.ItemId.ToString("D")), ("$revision", operation.BaseRevision),
            ("$base", operation.BaseValue), ("$local", operation.LocalValue));
    }

    private int Execute(SqliteTransaction tx, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Command(tx, sql, parameters);
        return command.ExecuteNonQuery();
    }

    private SqliteCommand Command(SqliteTransaction tx, string sql, params (string Name, object Value)[] parameters)
    {
        var command = _connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return command;
    }

    private void Execute(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public void Dispose() => _connection.Dispose();
}
