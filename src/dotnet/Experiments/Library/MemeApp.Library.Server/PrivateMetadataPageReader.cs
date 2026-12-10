using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MemeApp.Library.Server;

// Storage primitive only: the caller must establish the owner and protect any
// continuation before exposure. Neither this type nor its position is an API.
internal sealed class PrivateMetadataPageReader(string path)
{
    internal PrivateMetadataPage Read(string trustedOwner, string? afterId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trustedOwner);
        if (afterId is not null && !IsCanonicalId(afterId))
            throw new ArgumentException("Expected a canonical item ID.", nameof(afterId));

        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT i.ItemId, i.Tags FROM Items i
            WHERE i.Owner = $owner COLLATE BINARY
              AND ($after IS NULL OR i.ItemId > $after COLLATE BINARY)
              AND NOT EXISTS (
                  SELECT 1 FROM ItemTombstonesV2 t
                  WHERE t.Owner = i.Owner AND t.ItemId = i.ItemId)
            ORDER BY i.ItemId COLLATE BINARY
            LIMIT 101
            """;
        command.Parameters.AddWithValue("$owner", trustedOwner);
        command.Parameters.AddWithValue("$after", (object?)afterId ?? DBNull.Value);
        using var reader = command.ExecuteReader();
        var entries = new List<PrivateMetadataRow>();
        while (reader.Read())
        {
            var id = reader.GetString(0);
            if (!IsCanonicalId(id))
                throw new InvalidDataException("Stored item ID is not canonical.");
            var tags = JsonSerializer.Deserialize<string[]>(reader.GetString(1));
            if (tags is null || tags.Any(tag => tag is null))
                throw new InvalidDataException("Stored tags are invalid.");
            entries.Add(new PrivateMetadataRow(id, tags));
        }

        var hasMore = entries.Count > 100;
        if (hasMore)
            entries.RemoveAt(100);
        return new PrivateMetadataPage(entries.ToArray(), hasMore);
    }

    private static bool IsCanonicalId(string id) =>
        Guid.TryParseExact(id, "D", out var guid) && guid != Guid.Empty && guid.ToString("D") == id;
}

internal sealed record PrivateMetadataRow(string Id, string[] Tags);

internal sealed record PrivateMetadataPage(PrivateMetadataRow[] Entries, bool HasMore);
