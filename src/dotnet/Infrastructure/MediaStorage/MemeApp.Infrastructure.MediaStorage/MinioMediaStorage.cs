namespace MemeApp.Infrastructure.MediaStorage;

internal sealed class MinioMediaStorage(IAmazonS3 _s3, MinioSettings _settings) : IMediaStorage
{
    private const int UploadUrlExpiryMinutes = 15;

    public Uri GetDownloadUrl(StorageKey key, TimeSpan expiry)
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = _settings.Bucket,
            Key = key.Value,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(expiry),
        };
        return new Uri(_s3.GetPreSignedURL(request));
    }

    public Task<Uri> GetUploadUrlAsync(StorageKey key, string contentType, CancellationToken cancellationToken)
    {
        // GetPreSignedURL is a local HMAC computation — no network call, cancellationToken is not applicable.
        var request = new GetPreSignedUrlRequest
        {
            BucketName = _settings.Bucket,
            Key = key.Value,
            Verb = HttpVerb.PUT,
            ContentType = contentType,
            Expires = DateTime.UtcNow.AddMinutes(UploadUrlExpiryMinutes),
        };
        return Task.FromResult(new Uri(_s3.GetPreSignedURL(request)));
    }
}
