using MemeApp.Library.Server;
using Microsoft.Data.Sqlite;

static void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
}

static void ExpectFailure(Action action)
{
    try { action(); }
    catch (Exception e) when (e is SqliteException or System.Text.Json.JsonException or InvalidDataException or ArgumentException) { return; }
    throw new Exception("Expected failure");
}

// A new, unique directory is retained for safe inspection; no pre-existing
// paths are deleted and no service or network is used.
var directory = Path.Combine(Path.GetTempPath(), "memeapp-metadata-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
var path = Path.Combine(directory, "library.sqlite");
using var store = new LibraryStore(path);
var pageReader = new PrivateMetadataPageReader(path);
Check(pageReader.Read("empty").Entries.Length == 0, "Empty library");

var ids = Enumerable.Range(1, 201).Select(i => Guid.Parse($"00000000-0000-0000-0000-{i:x12}")).ToArray();
var ownerBExclusiveId = Guid.Parse("00000000-0000-0000-0000-0000000000ff");
foreach (var id in ids.Reverse())
    store.Create("owner-a", Guid.NewGuid(), id, ["shared", "a"]);
store.Create("owner-b", Guid.NewGuid(), ids[1], ["shared", "b"]);
store.Create("owner-b", Guid.NewGuid(), ownerBExclusiveId, ["shared", "b"]);
var ownerBPage = pageReader.Read("owner-b");
Check(!ownerBPage.HasMore, "Owner B has one page");
Check(ownerBPage.Entries.Select(e => e.Id).SequenceEqual(new[] { ids[1], ownerBExclusiveId }.Select(id => id.ToString("D")).Order(StringComparer.Ordinal)), "Owner B exact IDs");
Check(ownerBPage.Entries.All(e => e.Tags.SequenceEqual(["b", "shared"])), "Owner B exact tags");
Check(pageReader.Read("owner-a' OR 1=1 --").Entries.Length == 0, "Parameterized owner");

var all = new List<string>();
string? after = null;
var sizes = new List<int>();
while (true)
{
    var page = pageReader.Read("owner-a", after);
    sizes.Add(page.Entries.Length);
    Check(page.Entries.All(e => e.Tags.SequenceEqual(["a", "shared"])), "Owner A isolation");
    all.AddRange(page.Entries.Select(e => e.Id));
    if (!page.HasMore) break;
    after = page.Entries[^1].Id;
}
Check(sizes.SequenceEqual([100, 100, 1]), "Page sizes");
Check(all.SequenceEqual(ids.Select(id => id.ToString("D")).Order(StringComparer.Ordinal)), "Canonical order and traversal");
Check(!all.Contains(ownerBExclusiveId.ToString("D")), "Owner B exclusive ID absent from owner A");
Check(typeof(PrivateMetadataRow).GetProperties().Select(p => p.Name).Order().SequenceEqual(new[] { "Id", "Tags" }), "Only ID and tags");
ExpectFailure(() => pageReader.Read("owner-a", "not-a-guid"));

store.DeleteV2("owner-a", Guid.NewGuid(), ids[1], 1);
Check(!pageReader.Read("owner-a").Entries.Any(e => e.Id == ids[1].ToString("D")), "Tombstone");
Check(pageReader.Read("owner-b").Entries.Any(e => e.Id == ids[1].ToString("D")), "Other owner still live");

using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
{
    db.Open();
    using var command = db.CreateCommand();
    command.CommandText = "UPDATE Items SET Tags = 'not-json' WHERE Owner = $owner AND ItemId = $id";
    command.Parameters.AddWithValue("$owner", "owner-a");
    command.Parameters.AddWithValue("$id", ids[10].ToString("D"));
    command.ExecuteNonQuery();
}
ExpectFailure(() => pageReader.Read("owner-a")); // Earlier rows were read, but none may escape.
ExpectFailure(() => new PrivateMetadataPageReader(Path.Combine(directory, "missing.sqlite")).Read("owner-a"));
Console.WriteLine("Private metadata storage checks passed.");
