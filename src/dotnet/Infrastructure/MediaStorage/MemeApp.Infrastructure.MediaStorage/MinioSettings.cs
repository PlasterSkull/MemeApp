namespace MemeApp.Infrastructure.MediaStorage;

internal sealed class MinioSettings
{
    public required string Endpoint { get; init; }
    public required string AccessKey { get; init; }
    public required string SecretKey { get; init; }
    public string Bucket { get; init; } = "memes";
}
