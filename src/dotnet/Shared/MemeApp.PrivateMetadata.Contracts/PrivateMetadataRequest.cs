namespace MemeApp.PrivateMetadata.Contracts;

internal sealed record PrivateMetadataRequest(string? Continuation)
{
    public override string ToString() => nameof(PrivateMetadataRequest);
}
