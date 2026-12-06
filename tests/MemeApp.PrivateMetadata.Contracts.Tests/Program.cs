using System.Text.Json;
using MemeApp.PrivateMetadata.Contracts;

static void Check(bool condition, string description)
{
    if (!condition)
    {
        throw new InvalidOperationException(description);
    }
}

static bool Decode(out PrivateMetadataRequest? request, params KeyValuePair<string, object?>[] fields)
    => PrivateMetadataRequestDecoder.TryDecode(fields, out request);

Check(Decode(out var empty) && empty!.Continuation is null, "empty request");
Check(Decode(out var withToken, new KeyValuePair<string, object?>("continuation", "synthetic-cursor"))
    && withToken!.Continuation == "synthetic-cursor", "continuation request");
Check(!withToken!.ToString().Contains("synthetic-cursor", StringComparison.Ordinal),
    "request ToString excludes continuation");
Check(new PrivateMetadataRequest(null).ToString() == withToken.ToString(), "request ToString is independent of continuation");
Check(Decode(out var withNull, new KeyValuePair<string, object?>("continuation", null)) && withNull!.Continuation is null, "null continuation");
Check(!Decode(out var owner, new KeyValuePair<string, object?>("owner", "synthetic-owner")) && owner is null, "owner rejected");
Check(!Decode(out var unknown, new KeyValuePair<string, object?>("other", "synthetic-secret")) && unknown is null, "unknown rejected");
Check(!Decode(out var duplicate, new("continuation", "a"), new("continuation", "b")) && duplicate is null,
    "duplicate rejected");
Check(!Decode(out var wrongType, new KeyValuePair<string, object?>("continuation", 1)) && wrongType is null, "wrong type rejected");

var tags = new[] { "synthetic-tag" };
var records = new[] { new PrivateMetadataEntry("synthetic-id", tags) };
var success = new PrivateMetadataSuccess(records, "synthetic-cursor");
tags[0] = "changed";
records[0] = new PrivateMetadataEntry("changed", []);
Check(success.Entries[0].Id == "synthetic-id" && success.Entries[0].Tags[0] == "synthetic-tag",
    "success owns immutable values");
using (var json = JsonDocument.Parse(JsonSerializer.Serialize(success)))
{
    var root = json.RootElement;
    Check(root.EnumerateObject().Select(property => property.Name).Order().SequenceEqual(new[] { "Continuation", "Entries" }),
        "success fields");
    Check(root.GetProperty("Entries")[0].EnumerateObject().Select(property => property.Name).Order()
        .SequenceEqual(new[] { "Id", "Tags" }), "entry fields");
}

foreach (var category in Enum.GetValues<PrivateMetadataErrorCategory>())
{
    var failure = new PrivateMetadataFailure(category);
    string serialized = JsonSerializer.Serialize(failure);
    using var json = JsonDocument.Parse(serialized);
    Check(json.RootElement.EnumerateObject().Select(property => property.Name).SequenceEqual(new[] { "Category" }),
        "failure has only category");
    Check(!serialized.Contains("synthetic", StringComparison.Ordinal), "failure excludes synthetic sensitive values");
}

Check(Enum.GetValues<PrivateMetadataErrorCategory>().Length == 3, "three error categories");
try
{
    _ = new PrivateMetadataSuccess(Enumerable.Repeat(new PrivateMetadataEntry("id", []), 101), null);
    throw new InvalidOperationException("page limit not enforced");
}
catch (ArgumentException)
{
    // Expected.
}

Console.WriteLine("All synthetic private metadata contract tests passed.");
