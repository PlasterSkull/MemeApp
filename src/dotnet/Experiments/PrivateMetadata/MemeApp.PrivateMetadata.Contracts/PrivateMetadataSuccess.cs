using System.Collections.Immutable;

namespace MemeApp.PrivateMetadata.Contracts;

internal sealed class PrivateMetadataSuccess : PrivateMetadataResponse
{
    public PrivateMetadataSuccess(IEnumerable<PrivateMetadataEntry> entries, string? continuation)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var copy = entries.ToImmutableArray();
        if (copy.Length > 100 || copy.Any(entry => entry is null))
        {
            throw new ArgumentException("Entries must contain at most 100 records.", nameof(entries));
        }

        Entries = copy;
        Continuation = continuation;
    }

    public ImmutableArray<PrivateMetadataEntry> Entries { get; }
    public string? Continuation { get; }
}
