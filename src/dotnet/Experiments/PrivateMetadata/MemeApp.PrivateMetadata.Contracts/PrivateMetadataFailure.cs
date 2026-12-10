namespace MemeApp.PrivateMetadata.Contracts;

internal sealed class PrivateMetadataFailure : PrivateMetadataResponse
{
    public PrivateMetadataFailure(PrivateMetadataErrorCategory category)
    {
        if (!Enum.IsDefined(category))
        {
            throw new ArgumentOutOfRangeException(nameof(category));
        }

        Category = category;
    }

    public PrivateMetadataErrorCategory Category { get; }
}
