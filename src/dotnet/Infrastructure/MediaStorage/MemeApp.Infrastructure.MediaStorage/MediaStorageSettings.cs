namespace MemeApp.Infrastructure.MediaStorage;

internal sealed class MediaStorageSettings
{
    public string Bucket { get; set; } = "memes";
    public string SigningRegion { get; set; } = "us-east-1";
}
