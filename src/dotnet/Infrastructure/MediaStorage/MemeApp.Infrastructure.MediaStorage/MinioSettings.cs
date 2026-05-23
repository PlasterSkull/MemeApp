namespace MemeApp.Infrastructure.MediaStorage;

public sealed class MinioSettings
{
    public string Endpoint { get; init; } = "";
    public string AccessKey { get; init; } = "";
    public string SecretKey { get; init; } = "";
    public string Bucket { get; init; } = "memes";
}
