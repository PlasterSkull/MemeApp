using System.Collections.Immutable;

namespace MemeApp.PrivateMetadata.Contracts;

internal sealed class PrivateMetadataEntry
{
    public PrivateMetadataEntry(string id, IEnumerable<string> tags)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(tags);
        var copy = tags.ToImmutableArray();
        if (copy.Any(tag => tag is null))
        {
            throw new ArgumentException("Tags must contain only strings.", nameof(tags));
        }

        Id = id;
        Tags = copy;
    }

    public string Id { get; }
    public ImmutableArray<string> Tags { get; }
}
