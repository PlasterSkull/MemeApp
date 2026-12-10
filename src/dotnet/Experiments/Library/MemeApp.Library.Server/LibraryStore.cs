using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MemeApp.Sync;
using Microsoft.Data.Sqlite;

namespace MemeApp.Library.Server;

// Storage layer only. owner is trusted server-authenticated identity, never an RPC argument.
public sealed class LibraryStore : IDisposable
{
    private readonly SqliteConnection _db;

    public LibraryStore(string path)
    {
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try
        {
            _db.Open();
            using var command = _db.CreateCommand();
            command.CommandText = """
                PRAGMA foreign_keys = ON;
                CREATE TABLE IF NOT EXISTS Items (
                    Owner TEXT NOT NULL, ItemId TEXT NOT NULL, Revision INTEGER NOT NULL, Tags TEXT NOT NULL,
                    PRIMARY KEY (Owner, ItemId));
                CREATE TABLE IF NOT EXISTS Revisions (
                    Owner TEXT NOT NULL, ItemId TEXT NOT NULL, Revision INTEGER NOT NULL, Tags TEXT NOT NULL,
                    PRIMARY KEY (Owner, ItemId, Revision),
                    FOREIGN KEY (Owner, ItemId) REFERENCES Items (Owner, ItemId));
                CREATE TABLE IF NOT EXISTS AppliedOperations (
                    Owner TEXT NOT NULL, OperationId TEXT NOT NULL, ItemId TEXT NOT NULL, Fingerprint TEXT NOT NULL, Result TEXT NOT NULL,
                    PRIMARY KEY (Owner, OperationId));
                CREATE TABLE IF NOT EXISTS ItemMedia (
                    Owner TEXT NOT NULL, ItemId TEXT NOT NULL, MediaId TEXT NOT NULL, ContentType TEXT NOT NULL, Name TEXT NOT NULL,
                    PRIMARY KEY (Owner, ItemId),
                    FOREIGN KEY (Owner, ItemId) REFERENCES Items (Owner, ItemId));
                CREATE TABLE IF NOT EXISTS OwnerVersions (Owner TEXT PRIMARY KEY NOT NULL, Version INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS ItemTombstonesV2 (
                    Owner TEXT NOT NULL, ItemId TEXT NOT NULL, Revision INTEGER NOT NULL CHECK (Revision > 1),
                    PRIMARY KEY (Owner, ItemId),
                    FOREIGN KEY (Owner, ItemId) REFERENCES Items (Owner, ItemId));
                CREATE TABLE IF NOT EXISTS DeletionOperationsV2 (
                    Owner TEXT NOT NULL, OperationId TEXT NOT NULL, Fingerprint TEXT NOT NULL, Result TEXT NOT NULL,
                    PRIMARY KEY (Owner, OperationId));
                CREATE TRIGGER IF NOT EXISTS AppliedOperationsV2Collision
                BEFORE INSERT ON AppliedOperations
                WHEN EXISTS (SELECT 1 FROM DeletionOperationsV2 WHERE Owner = NEW.Owner AND OperationId = NEW.OperationId)
                BEGIN SELECT RAISE(ABORT, 'Operation id already used by deletion'); END;
                CREATE TABLE IF NOT EXISTS LibraryMigrations (Name TEXT PRIMARY KEY NOT NULL);
                """;
            command.ExecuteNonQuery();
            MigrateMediaRevisions();
        }
        catch
        {
            _db.Dispose();
            throw;
        }
    }

    // Older servers did not revision attachments. Invalidate all pre-migration
    // snapshots of media-bearing items once, retaining the old tag revisions.
    private void MigrateMediaRevisions()
    {
        using var tx = _db.BeginTransaction();
        using (var marker = Command(tx, "SELECT 1 FROM LibraryMigrations WHERE Name = $name", ("$name", "media-revisions-v1")))
        {
            if (marker.ExecuteScalar() is not null)
            {
                tx.Commit();
                return;
            }
        }
        using (var overflow = Command(tx, """
            SELECT 1 FROM Items i JOIN ItemMedia m ON m.Owner = i.Owner AND m.ItemId = i.ItemId
            WHERE i.Revision = 9223372036854775807
              AND NOT EXISTS (SELECT 1 FROM ItemTombstonesV2 t WHERE t.Owner = i.Owner AND t.ItemId = i.ItemId) LIMIT 1
            """))
            if (overflow.ExecuteScalar() is not null)
                throw new OverflowException("Cannot migrate media item revision.");
        Execute(tx, """
            INSERT INTO Revisions (Owner, ItemId, Revision, Tags)
            SELECT i.Owner, i.ItemId, i.Revision + 1, i.Tags FROM Items i
            JOIN ItemMedia m ON m.Owner = i.Owner AND m.ItemId = i.ItemId
            WHERE NOT EXISTS (SELECT 1 FROM ItemTombstonesV2 t WHERE t.Owner = i.Owner AND t.ItemId = i.ItemId)
            """);
        Execute(tx, """
            UPDATE Items SET Revision = Revision + 1
            WHERE EXISTS (SELECT 1 FROM ItemMedia m WHERE m.Owner = Items.Owner AND m.ItemId = Items.ItemId)
              AND NOT EXISTS (SELECT 1 FROM ItemTombstonesV2 t WHERE t.Owner = Items.Owner AND t.ItemId = Items.ItemId)
            """);
        Execute(tx, """
            INSERT INTO OwnerVersions (Owner, Version)
            SELECT DISTINCT m.Owner, 1 FROM ItemMedia m
            WHERE NOT EXISTS (SELECT 1 FROM ItemTombstonesV2 t WHERE t.Owner = m.Owner AND t.ItemId = m.ItemId)
            ON CONFLICT(Owner) DO UPDATE SET Version = Version + 1
            """);
        Execute(tx, "INSERT INTO LibraryMigrations (Name) VALUES ($name)", ("$name", "media-revisions-v1"));
        tx.Commit();
    }

    public void Create(string owner, Guid operationId, Guid itemId, string[] tags)
    {
        ValidateOwner(owner);
        if (itemId == Guid.Empty || operationId == Guid.Empty)
            throw new ArgumentException("Item id and operation id are required.");
        var json = EncodeTags(tags);
        var fingerprint = Fingerprint($"create\n{itemId:D}\n{json}");
        var op = operationId.ToString("D");
        using var tx = _db.BeginTransaction();
        RequireLegacyCompatible(tx, owner);
        using (var prior = Command(tx, "SELECT Fingerprint FROM AppliedOperations WHERE Owner = $owner AND OperationId = $op",
            ("$owner", owner), ("$op", op)))
        {
            var existing = (string?)prior.ExecuteScalar();
            if (existing is not null)
            {
                if (!StringComparer.Ordinal.Equals(existing, fingerprint))
                    throw new InvalidOperationException("Operation id was already used with different content.");
                tx.Commit();
                return;
            }
        }
        Execute(tx, "INSERT INTO Items (Owner, ItemId, Revision, Tags) VALUES ($owner, $item, 1, $tags)",
            ("$owner", owner), ("$item", itemId.ToString("D")), ("$tags", json));
        Execute(tx, "INSERT INTO Revisions (Owner, ItemId, Revision, Tags) VALUES ($owner, $item, 1, $tags)",
            ("$owner", owner), ("$item", itemId.ToString("D")), ("$tags", json));
        Execute(tx, "INSERT INTO AppliedOperations (Owner, OperationId, ItemId, Fingerprint, Result) VALUES ($owner, $op, $item, $fingerprint, $result)",
            ("$owner", owner), ("$op", op), ("$item", itemId.ToString("D")), ("$fingerprint", fingerprint), ("$result", "{}"));
        BumpVersion(tx, owner);
        tx.Commit();
    }

    // The caller must have verified the complete media for this owner before this transaction.
    public void CreateMediaItem(string owner, Guid operationId, Guid itemId, string[] tags, MediaInfo media)
        => CreateMediaItemCore(owner, operationId, itemId, tags, media, false);

    // Experimental storage only; see docs/media-v2-storage-boundary.md before adapting.
    public void CreateMediaItemV2(string owner, Guid operationId, Guid itemId, string[] tags, MediaInfo media)
        => CreateMediaItemCore(owner, operationId, itemId, tags, media, true);

    private void CreateMediaItemCore(string owner, Guid operationId, Guid itemId, string[] tags, MediaInfo media, bool v2)
    {
        ValidateOwner(owner);
        ValidateMedia(operationId, itemId, media);
        var json = EncodeTags(tags);
        var item = itemId.ToString("D");
        var op = operationId.ToString("D");
        var fingerprint = Fingerprint($"{(v2 ? "create-media-v2" : "create-media")}\n{item}\n{json}\n{JsonSerializer.Serialize(media)}");
        using var tx = _db.BeginTransaction();
        if (!v2)
            RequireLegacyCompatible(tx, owner);
        using (var prior = Command(tx, "SELECT Fingerprint FROM AppliedOperations WHERE Owner = $owner AND OperationId = $op",
            ("$owner", owner), ("$op", op)))
        {
            var existing = (string?)prior.ExecuteScalar();
            if (existing is not null)
            {
                if (!StringComparer.Ordinal.Equals(existing, fingerprint))
                    throw new InvalidOperationException("Operation id was already used with different content.");
                tx.Commit();
                return;
            }
        }
        RequireUnusedDeletionOperation(tx, owner, op);
        if (v2)
        {
            using var existingItem = Command(tx, "SELECT 1 FROM Items WHERE Owner = $owner AND ItemId = $item",
                ("$owner", owner), ("$item", item));
            if (existingItem.ExecuteScalar() is not null)
                throw new InvalidOperationException("Item id already exists, including deleted items.");
        }
        Execute(tx, "INSERT INTO Items (Owner, ItemId, Revision, Tags) VALUES ($owner, $item, 1, $tags)",
            ("$owner", owner), ("$item", item), ("$tags", json));
        Execute(tx, "INSERT INTO Revisions (Owner, ItemId, Revision, Tags) VALUES ($owner, $item, 1, $tags)",
            ("$owner", owner), ("$item", item), ("$tags", json));
        Execute(tx, "INSERT INTO ItemMedia (Owner, ItemId, MediaId, ContentType, Name) VALUES ($owner, $item, $media, $type, $name)",
            ("$owner", owner), ("$item", item), ("$media", media.MediaId), ("$type", media.ContentType), ("$name", media.Name));
        Execute(tx, "INSERT INTO AppliedOperations (Owner, OperationId, ItemId, Fingerprint, Result) VALUES ($owner, $op, $item, $fingerprint, $result)",
            ("$owner", owner), ("$op", op), ("$item", item), ("$fingerprint", fingerprint), ("$result", "{}"));
        BumpVersion(tx, owner);
        tx.Commit();
    }

    public (long Revision, string[] Tags)? Read(string owner, Guid itemId)
    {
        ValidateOwner(owner);
        using var tx = _db.BeginTransaction(deferred: true);
        RequireLegacyCompatible(tx, owner);
        using var command = _db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT Revision, Tags FROM Items WHERE Owner = $owner AND ItemId = $item";
        command.Parameters.AddWithValue("$owner", owner);
        command.Parameters.AddWithValue("$item", itemId.ToString("D"));
        using var reader = command.ExecuteReader();
        return reader.Read() ? (reader.GetInt64(0), DecodeTags(reader.GetString(1))) : null;
    }

    public LibraryEntry[] List(string owner)
    {
        ValidateOwner(owner);
        using var tx = _db.BeginTransaction(deferred: true);
        RequireLegacyCompatible(tx, owner);
        using var command = _db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            SELECT i.ItemId, i.Revision, i.Tags, m.MediaId, m.ContentType, m.Name
            FROM Items i LEFT JOIN ItemMedia m ON m.Owner = i.Owner AND m.ItemId = i.ItemId
            WHERE i.Owner = $owner ORDER BY i.ItemId LIMIT 51
            """;
        command.Parameters.AddWithValue("$owner", owner);
        using var reader = command.ExecuteReader();
        var result = new List<LibraryEntry>();
        while (reader.Read())
        {
            var media = reader.IsDBNull(3) ? null : new MediaInfo(reader.GetString(3), reader.GetString(4), reader.GetString(5));
            result.Add(new(Guid.Parse(reader.GetString(0)), reader.GetInt64(1), DecodeTags(reader.GetString(2)), media));
        }
        if (result.Count > 50)
            throw new InvalidOperationException("Use paged listing for libraries larger than 50 items.");
        return result.ToArray();
    }

    // Replica pages contain only items with media. List and Read retain metadata-only items.
    // Stable ordering, bounded response, and an owner-scoped change counter.
    // Clients must restart the scan if the version changes during the scan.
    public LibraryPage ListPage(string owner, string after, int limit)
    {
        ValidateOwner(owner);
        if (after is null || (after.Length != 0 && !Guid.TryParseExact(after, "D", out _)) || limit is < 1 or > 50)
            throw new ArgumentException("Invalid pagination.");
        using var tx = _db.BeginTransaction(deferred: true);
        RequireLegacyCompatible(tx, owner);
        long version;
        using (var versionCommand = Command(tx, "SELECT Version FROM OwnerVersions WHERE Owner = $owner", ("$owner", owner)))
            version = (long?)versionCommand.ExecuteScalar() ?? 0;
        using var command = Command(tx, """
            SELECT i.ItemId, i.Revision, i.Tags, m.MediaId, m.ContentType, m.Name
            FROM Items i INNER JOIN ItemMedia m ON m.Owner = i.Owner AND m.ItemId = i.ItemId
            WHERE i.Owner = $owner AND i.ItemId > $after ORDER BY i.ItemId LIMIT $limit
            """, ("$owner", owner), ("$after", after.ToLowerInvariant()), ("$limit", limit + 1));
        using var reader = command.ExecuteReader();
        var result = new List<LibraryEntry>();
        while (reader.Read())
        {
            var media = new MediaInfo(reader.GetString(3), reader.GetString(4), reader.GetString(5));
            result.Add(new(Guid.Parse(reader.GetString(0)), reader.GetInt64(1), DecodeTags(reader.GetString(2)), media));
        }
        var more = result.Count > limit;
        if (more)
            result.RemoveAt(result.Count - 1);
        reader.Close();
        tx.Commit();
        return new(version, more, result.Count == 0 ? "" : result[^1].ItemId.ToString("D"), result.ToArray());
    }

    // V2 pages are versioned using the same owner snapshot counter as live items.
    // Clients must restart the entire scan when the version changes.
    public TombstonePageV2 ListTombstonesV2(string owner, string after, int limit)
    {
        ValidateOwner(owner);
        if (after is null || (after.Length != 0 && !Guid.TryParseExact(after, "D", out _)) || limit is < 1 or > 50)
            throw new ArgumentException("Invalid pagination.");
        using var tx = _db.BeginTransaction(deferred: true);
        long version;
        using (var versionCommand = Command(tx, "SELECT Version FROM OwnerVersions WHERE Owner = $owner", ("$owner", owner)))
            version = (long?)versionCommand.ExecuteScalar() ?? 0;
        using var command = Command(tx, """
            SELECT ItemId, Revision FROM ItemTombstonesV2
            WHERE Owner = $owner AND ItemId > $after ORDER BY ItemId LIMIT $limit
            """, ("$owner", owner), ("$after", after.ToLowerInvariant()), ("$limit", limit + 1));
        using var reader = command.ExecuteReader();
        var result = new List<TombstoneV2>();
        while (reader.Read())
            result.Add(new(Guid.Parse(reader.GetString(0)), reader.GetInt64(1)));
        var more = result.Count > limit;
        if (more)
            result.RemoveAt(result.Count - 1);
        reader.Close();
        tx.Commit();
        return new(version, more, result.Count == 0 ? "" : result[^1].ItemId.ToString("D"), result.ToArray());
    }

    // Internal server foundation only: not registered as a public deletion RPC.
    // All operations, including conflicts, have durable owner-scoped retry results.
    public DeletionResultV2 DeleteV2(string owner, Guid operationId, Guid itemId, long baseRevision)
    {
        ValidateOwner(owner);
        if (operationId == Guid.Empty || itemId == Guid.Empty || baseRevision < 1)
            throw new ArgumentException("Invalid deletion.");
        var op = operationId.ToString("D");
        var item = itemId.ToString("D");
        var fingerprint = Fingerprint($"delete-v2\n{item}\n{baseRevision}");
        using var tx = _db.BeginTransaction();
        using (var prior = Command(tx, "SELECT Fingerprint, Result FROM DeletionOperationsV2 WHERE Owner = $owner AND OperationId = $op",
            ("$owner", owner), ("$op", op)))
        using (var reader = prior.ExecuteReader())
        {
            if (reader.Read())
            {
                if (!StringComparer.Ordinal.Equals(reader.GetString(0), fingerprint))
                    throw new InvalidOperationException("Operation id was already used with different content.");
                var previous = JsonSerializer.Deserialize<DeletionResultV2>(reader.GetString(1))
                    ?? throw new InvalidDataException("Invalid stored deletion result.");
                reader.Close();
                tx.Commit();
                return previous;
            }
        }
        using (var prior = Command(tx, "SELECT 1 FROM AppliedOperations WHERE Owner = $owner AND OperationId = $op",
            ("$owner", owner), ("$op", op)))
            if (prior.ExecuteScalar() is not null)
                throw new InvalidOperationException("Operation id was already used with different content.");

        long revision;
        string[] tags;
        bool deleted;
        using (var query = Command(tx, """
            SELECT i.Revision, i.Tags, t.Revision FROM Items i
            LEFT JOIN ItemTombstonesV2 t ON t.Owner = i.Owner AND t.ItemId = i.ItemId
            WHERE i.Owner = $owner AND i.ItemId = $item
            """, ("$owner", owner), ("$item", item)))
        using (var reader = query.ExecuteReader())
        {
            if (!reader.Read())
                throw new KeyNotFoundException("Item not found.");
            deleted = !reader.IsDBNull(2);
            revision = deleted ? reader.GetInt64(2) : reader.GetInt64(0);
            tags = DecodeTags(reader.GetString(1));
        }
        using (var baseline = Command(tx, """
            SELECT 1 FROM Revisions WHERE Owner = $owner AND ItemId = $item AND Revision = $revision
            """, ("$owner", owner), ("$item", item), ("$revision", baseRevision)))
            if (baseline.ExecuteScalar() is null && !(deleted && baseRevision == revision))
                throw new InvalidOperationException("Base revision is unavailable.");
        DeletionResultV2 result;
        if (deleted || revision != baseRevision)
            result = new("conflict", revision, deleted, tags);
        else
        {
            revision = checked(revision + 1);
            Execute(tx, "INSERT INTO ItemTombstonesV2 (Owner, ItemId, Revision) VALUES ($owner, $item, $revision)",
                ("$owner", owner), ("$item", item), ("$revision", revision));
            BumpVersion(tx, owner);
            result = new("applied", revision, true, tags);
        }
        Execute(tx, "INSERT INTO DeletionOperationsV2 (Owner, OperationId, Fingerprint, Result) VALUES ($owner, $op, $fingerprint, $result)",
            ("$owner", owner), ("$op", op), ("$fingerprint", fingerprint), ("$result", JsonSerializer.Serialize(result)));
        tx.Commit();
        return result;
    }

    // A single ordered scan includes all live metadata-only and media items as
    // well as tombstones. Version changes require the caller to restart the scan.
    public LibraryPageV2 ListPageV2(string owner, string after, int limit)
    {
        ValidateOwner(owner);
        if (after is null || (after.Length != 0 && !Guid.TryParseExact(after, "D", out _)) || limit is < 1 or > 50)
            throw new ArgumentException("Invalid pagination.");
        using var tx = _db.BeginTransaction(deferred: true);
        long version;
        using (var versionCommand = Command(tx, "SELECT Version FROM OwnerVersions WHERE Owner = $owner", ("$owner", owner)))
            version = (long?)versionCommand.ExecuteScalar() ?? 0;
        using var command = Command(tx, """
            SELECT i.ItemId, i.Revision, i.Tags, m.MediaId, m.ContentType, m.Name, t.Revision
            FROM Items i
            LEFT JOIN ItemMedia m ON m.Owner = i.Owner AND m.ItemId = i.ItemId
            LEFT JOIN ItemTombstonesV2 t ON t.Owner = i.Owner AND t.ItemId = i.ItemId
            WHERE i.Owner = $owner AND i.ItemId > $after ORDER BY i.ItemId LIMIT $limit
            """, ("$owner", owner), ("$after", after.ToLowerInvariant()), ("$limit", limit + 1));
        using var reader = command.ExecuteReader();
        var result = new List<LibraryEntryV2>();
        while (reader.Read())
        {
            var deleted = !reader.IsDBNull(6);
            var media = deleted || reader.IsDBNull(3) ? null : new MediaInfo(reader.GetString(3), reader.GetString(4), reader.GetString(5));
            result.Add(new(Guid.Parse(reader.GetString(0)), deleted ? reader.GetInt64(6) : reader.GetInt64(1),
                deleted, deleted ? null : DecodeTags(reader.GetString(2)), media));
        }
        var more = result.Count > limit;
        if (more)
            result.RemoveAt(result.Count - 1);
        reader.Close();
        tx.Commit();
        return new(version, more, result.Count == 0 ? "" : result[^1].ItemId.ToString("D"), result.ToArray());
    }

    // History is retained; deciding whether a conflict is resolved is left to the client for now.
    public StoredConflict[] Conflicts(string owner)
    {
        ValidateOwner(owner);
        using var tx = _db.BeginTransaction(deferred: true);
        RequireLegacyCompatible(tx, owner);
        using var command = _db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT OperationId, ItemId, Result FROM AppliedOperations WHERE Owner = $owner";
        command.Parameters.AddWithValue("$owner", owner);
        using var reader = command.ExecuteReader();
        var result = new List<StoredConflict>();
        while (reader.Read())
        {
            var value = reader.GetString(2);
            if (value == "{}")
                continue;
            var parsed = JsonSerializer.Deserialize<TagUpdateResult>(value) ?? throw new InvalidDataException("Invalid stored result.");
            if (parsed.Status == "conflict")
                result.Add(new(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), parsed));
        }
        return result.ToArray();
    }

    // The caller must first verify that this owner's media exists and is complete.
    public void AttachMedia(string owner, Guid operationId, Guid itemId, MediaInfo media)
        => AttachMediaCore(owner, operationId, itemId, media, false);

    // Experimental storage only. Replays remain valid after deletion; see docs/media-v2-storage-boundary.md.
    public void AttachMediaV2(string owner, Guid operationId, Guid itemId, MediaInfo media)
        => AttachMediaCore(owner, operationId, itemId, media, true);

    private void AttachMediaCore(string owner, Guid operationId, Guid itemId, MediaInfo media, bool v2)
    {
        ValidateOwner(owner);
        ValidateMedia(operationId, itemId, media);
        var op = operationId.ToString("D");
        var item = itemId.ToString("D");
        var fingerprint = Fingerprint($"{(v2 ? "attach-v2" : "attach")}\n{item}\n{JsonSerializer.Serialize(media)}");
        using var tx = _db.BeginTransaction();
        if (!v2)
            RequireLegacyCompatible(tx, owner);
        using (var prior = Command(tx, "SELECT Fingerprint FROM AppliedOperations WHERE Owner = $owner AND OperationId = $op",
            ("$owner", owner), ("$op", op)))
        {
            var existing = (string?)prior.ExecuteScalar();
            if (existing is not null)
            {
                if (!StringComparer.Ordinal.Equals(existing, fingerprint))
                    throw new InvalidOperationException("Operation id was already used with different content.");
                tx.Commit();
                return;
            }
        }
        RequireUnusedDeletionOperation(tx, owner, op);
        if (v2)
        {
            using var target = Command(tx, """
                SELECT t.ItemId FROM Items i
                LEFT JOIN ItemTombstonesV2 t ON t.Owner = i.Owner AND t.ItemId = i.ItemId
                WHERE i.Owner = $owner AND i.ItemId = $item
                """, ("$owner", owner), ("$item", item));
            using var reader = target.ExecuteReader();
            if (!reader.Read())
                throw new KeyNotFoundException("Item not found.");
            if (!reader.IsDBNull(0))
                throw new InvalidOperationException("Cannot attach media to a deleted item.");
        }
        Execute(tx, "INSERT INTO ItemMedia (Owner, ItemId, MediaId, ContentType, Name) VALUES ($owner, $item, $media, $type, $name)",
            ("$owner", owner), ("$item", item), ("$media", media.MediaId), ("$type", media.ContentType), ("$name", media.Name));
        // Attachment changes the item state even when its tags do not change.
        // Preserve the old tag revision so legacy updates can still merge.
        long revision;
        string tags;
        using (var query = Command(tx, "SELECT Revision, Tags FROM Items WHERE Owner = $owner AND ItemId = $item",
            ("$owner", owner), ("$item", item)))
        using (var reader = query.ExecuteReader())
        {
            if (!reader.Read())
                throw new KeyNotFoundException("Item not found.");
            revision = checked(reader.GetInt64(0) + 1);
            tags = reader.GetString(1);
        }
        Execute(tx, "UPDATE Items SET Revision = $revision WHERE Owner = $owner AND ItemId = $item",
            ("$revision", revision), ("$owner", owner), ("$item", item));
        Execute(tx, "INSERT INTO Revisions (Owner, ItemId, Revision, Tags) VALUES ($owner, $item, $revision, $tags)",
            ("$owner", owner), ("$item", item), ("$revision", revision), ("$tags", tags));
        Execute(tx, "INSERT INTO AppliedOperations (Owner, OperationId, ItemId, Fingerprint, Result) VALUES ($owner, $op, $item, $fingerprint, $result)",
            ("$owner", owner), ("$op", op), ("$item", item), ("$fingerprint", fingerprint), ("$result", "{}"));
        BumpVersion(tx, owner);
        tx.Commit();
    }

    public MediaInfo? ReadMediaInfo(string owner, Guid itemId)
    {
        ValidateOwner(owner);
        using var tx = _db.BeginTransaction(deferred: true);
        RequireLegacyCompatible(tx, owner);
        using var command = _db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT MediaId, ContentType, Name FROM ItemMedia WHERE Owner = $owner AND ItemId = $item";
        command.Parameters.AddWithValue("$owner", owner);
        command.Parameters.AddWithValue("$item", itemId.ToString("D"));
        using var reader = command.ExecuteReader();
        return reader.Read() ? new(reader.GetString(0), reader.GetString(1), reader.GetString(2)) : null;
    }

    public TagUpdateResult UpdateTags(string owner, Guid operationId, Guid itemId, long baseRevision, string[] tags)
        => UpdateTagsCore(owner, operationId, itemId, baseRevision, tags, false);

    // Experimental storage foundation only; owner must be authenticated by the caller.
    // A replay returns its original result even if the item was subsequently deleted.
    public TagUpdateResult UpdateTagsV2(string owner, Guid operationId, Guid itemId, long baseRevision, string[] tags)
        => UpdateTagsCore(owner, operationId, itemId, baseRevision, tags, true);

    // Internal experiment: a separate fingerprint prevents accidental replay of
    // an old V2 operation through a protocol with different terminal outcomes.
    internal TagWriteResultV2 UpdateTagsDurableV2(string owner, Guid operationId, Guid itemId, long baseRevision, string[] baseTags, string[] tags)
    {
        ArgumentNullException.ThrowIfNull(baseTags);
        var result = UpdateTagsCore(owner, operationId, itemId, baseRevision, tags, true, baseTags);
        return new(operationId, itemId, baseRevision, result.Status, result.Revision,
            result.Base, result.Local, result.Remote, result.Value);
    }

    private TagUpdateResult UpdateTagsCore(string owner, Guid operationId, Guid itemId, long baseRevision, string[] tags, bool v2, string[]? durableBase = null)
    {
        ValidateOwner(owner);
        if (operationId == Guid.Empty || itemId == Guid.Empty || baseRevision < 1)
            throw new ArgumentException("Invalid update.");
        var localJson = EncodeTags(tags);
        var local = DecodeTags(localJson);
        var baseJson = durableBase is null ? null : EncodeTags(durableBase);
        var fingerprint = Fingerprint($"{(baseJson is not null ? "update-v2-durable" : v2 ? "update-v2" : "update")}\n{itemId:D}\n{baseRevision}\n{(baseJson is null ? "" : baseJson + "\n")}{localJson}");
        var item = itemId.ToString("D");
        var operation = operationId.ToString("D");
        using var tx = _db.BeginTransaction();
        if (!v2)
            RequireLegacyCompatible(tx, owner);
        using (var prior = Command(tx, "SELECT Fingerprint, Result FROM AppliedOperations WHERE Owner = $owner AND OperationId = $op",
            ("$owner", owner), ("$op", operation)))
        using (var reader = prior.ExecuteReader())
        {
            if (reader.Read())
            {
                if (!StringComparer.Ordinal.Equals(reader.GetString(0), fingerprint))
                    throw new InvalidOperationException("Operation id was already used with different content.");
                var previous = JsonSerializer.Deserialize<TagUpdateResult>(reader.GetString(1))!;
                reader.Close();
                tx.Commit();
                return previous;
            }
        }
        using (var prior = Command(tx, "SELECT 1 FROM DeletionOperationsV2 WHERE Owner = $owner AND OperationId = $op",
            ("$owner", owner), ("$op", operation)))
            if (prior.ExecuteScalar() is not null)
                throw new InvalidOperationException("Operation id was already used with different content.");
        long currentRevision;
        long? tombstoneRevision;
        string[] current;
        using (var query = Command(tx, """
            SELECT i.Revision, i.Tags, t.Revision FROM Items i
            LEFT JOIN ItemTombstonesV2 t ON t.Owner = i.Owner AND t.ItemId = i.ItemId
            WHERE i.Owner = $owner AND i.ItemId = $item
            """,
            ("$owner", owner), ("$item", item)))
        using (var reader = query.ExecuteReader())
        {
            if (!reader.Read())
                throw new KeyNotFoundException("Item not found.");
            tombstoneRevision = reader.IsDBNull(2) ? null : reader.GetInt64(2);
            if (tombstoneRevision is not null && baseJson is null)
                throw new InvalidOperationException("Cannot update a deleted item.");
            currentRevision = reader.GetInt64(0);
            current = DecodeTags(reader.GetString(1));
        }
        string[] baseline;
        using (var query = Command(tx, "SELECT Tags FROM Revisions WHERE Owner = $owner AND ItemId = $item AND Revision = $revision",
            ("$owner", owner), ("$item", item), ("$revision", baseRevision)))
        {
            var value = (string?)query.ExecuteScalar();
            if (value is null)
                throw new InvalidOperationException("Base revision is unavailable.");
            baseline = DecodeTags(value);
        }
        if (baseJson is not null && !StringComparer.Ordinal.Equals(baseJson, EncodeTags(baseline)))
            throw new InvalidOperationException("Supplied base does not match the stored revision.");
        if (tombstoneRevision is not null)
        {
            var deleted = new TagUpdateResult("deleted", tombstoneRevision.Value, baseline, local, [], []);
            Execute(tx, "INSERT INTO AppliedOperations (Owner, OperationId, ItemId, Fingerprint, Result) VALUES ($owner, $op, $item, $fingerprint, $result)",
                ("$owner", owner), ("$op", operation), ("$item", item), ("$fingerprint", fingerprint), ("$result", JsonSerializer.Serialize(deleted)));
            tx.Commit();
            return deleted;
        }

        TagUpdateResult result;
        if (MayBeConflictingRename(baseline, local, current))
            result = new("conflict", currentRevision, baseline, local, current, []);
        else
        {
            var merged = ThreeWayMerge.Tags(baseline, local, current);
            if (merged.Length > 100)
                result = new("conflict", currentRevision, baseline, local, current, []);
            else
            {
                if (!SameTags(current, merged))
                {
                    currentRevision = checked(currentRevision + 1);
                    var mergedJson = EncodeTags(merged);
                    Execute(tx, "UPDATE Items SET Revision = $revision, Tags = $tags WHERE Owner = $owner AND ItemId = $item",
                        ("$revision", currentRevision), ("$tags", mergedJson), ("$owner", owner), ("$item", item));
                    Execute(tx, "INSERT INTO Revisions (Owner, ItemId, Revision, Tags) VALUES ($owner, $item, $revision, $tags)",
                        ("$owner", owner), ("$item", item), ("$revision", currentRevision), ("$tags", mergedJson));
                    BumpVersion(tx, owner);
                }
                else
                {
                    // Set equality ignores casing; a no-op must report the
                    // spelling actually stored for this revision.
                    merged = current;
                }
                result = new("applied", currentRevision, baseline, local, current, merged);
            }
        }
        Execute(tx, "INSERT INTO AppliedOperations (Owner, OperationId, ItemId, Fingerprint, Result) VALUES ($owner, $op, $item, $fingerprint, $result)",
            ("$owner", owner), ("$op", operation), ("$item", item), ("$fingerprint", fingerprint), ("$result", JsonSerializer.Serialize(result)));
        tx.Commit();
        return result;
    }

    private static bool MayBeConflictingRename(string[] baseline, string[] local, string[] remote)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var removedBoth = baseline.Except(local, comparer).Intersect(baseline.Except(remote, comparer), comparer).Any();
        var localAdded = local.Except(baseline, comparer).ToHashSet(comparer);
        var remoteAdded = remote.Except(baseline, comparer).ToHashSet(comparer);
        return removedBoth && (localAdded.Count > 0 || remoteAdded.Count > 0) && !localAdded.SetEquals(remoteAdded);
    }

    private static bool SameTags(string[] left, string[] right) => left.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(right);

    private static string EncodeTags(string[] tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Length > 100 || tags.Any(x => x is null || x.Length > 100))
            throw new ArgumentException("Too many tags or tag too long.", nameof(tags));
        return JsonSerializer.Serialize(ThreeWayMerge.Tags([], tags, []));
    }

    private static string[] DecodeTags(string value) => JsonSerializer.Deserialize<string[]>(value) ?? throw new InvalidDataException("Invalid tags.");

    private static string Fingerprint(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static void ValidateOwner(string owner) => ArgumentException.ThrowIfNullOrWhiteSpace(owner);

    private void RequireUnusedDeletionOperation(SqliteTransaction tx, string owner, string operation)
    {
        using var prior = Command(tx, "SELECT 1 FROM DeletionOperationsV2 WHERE Owner = $owner AND OperationId = $op",
            ("$owner", owner), ("$op", operation));
        if (prior.ExecuteScalar() is not null)
            throw new InvalidOperationException("Operation id was already used with different content.");
    }

    // V1 snapshots cannot represent deletion. Do not let a legacy client install
    // an incomplete snapshot or acknowledge writes after any owner deletion.
    // Both gate and operation use the same SQLite transaction and snapshot.
    private void RequireLegacyCompatible(SqliteTransaction tx, string owner)
    {
        using var command = Command(tx, "SELECT 1 FROM ItemTombstonesV2 WHERE Owner = $owner LIMIT 1", ("$owner", owner));
        if (command.ExecuteScalar() is not null)
            throw new InvalidOperationException("This library requires a deletion-aware sync client.");
    }

    private void BumpVersion(SqliteTransaction tx, string owner) => Execute(tx, """
        INSERT INTO OwnerVersions (Owner, Version) VALUES ($owner, 1)
        ON CONFLICT(Owner) DO UPDATE SET Version = Version + 1
        """, ("$owner", owner));

    private static void ValidateMedia(Guid operationId, Guid itemId, MediaInfo media)
    {
        ArgumentNullException.ThrowIfNull(media);
        if (operationId == Guid.Empty || itemId == Guid.Empty || media.MediaId is null || media.MediaId.Length != 64
            || media.MediaId.Any(x => !((x >= '0' && x <= '9') || (x >= 'a' && x <= 'f')))
            || media.ContentType is not ("image/png" or "image/jpeg" or "image/gif" or "video/mp4" or "video/webm")
            || string.IsNullOrWhiteSpace(media.Name) || media.Name.Length > 200)
            throw new ArgumentException("Invalid media metadata.", nameof(media));
    }

    private int Execute(SqliteTransaction tx, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Command(tx, sql, parameters);
        return command.ExecuteNonQuery();
    }

    private SqliteCommand Command(SqliteTransaction tx, string sql, params (string Name, object Value)[] parameters)
    {
        var command = _db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return command;
    }

    public void Dispose() => _db.Dispose();
}
