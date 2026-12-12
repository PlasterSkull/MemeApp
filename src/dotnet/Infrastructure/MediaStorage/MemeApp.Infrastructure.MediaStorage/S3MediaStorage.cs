using Microsoft.Extensions.Options;

namespace MemeApp.Infrastructure.MediaStorage;

internal sealed class S3MediaStorage([FromKeyedServices("seaweedfs")] IAmazonS3 _s3, IOptions<MediaStorageSettings> settings) : IMediaStorage
{
    private readonly string _bucket = settings.Value.Bucket;
    private const int UploadUrlExpiryMinutes = 15;

    public Uri GetDownloadUrl(StorageKey key, TimeSpan expiry)
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = _bucket,
            Protocol = _s3.Config.UseHttp ? Protocol.HTTP : Protocol.HTTPS,
            Key = key.Value,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(expiry),
        };
        return new Uri(_s3.GetPreSignedURL(request));
    }

    public Task<Uri> GetUploadUrlAsync(StorageKey key, string contentType, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = new GetPreSignedUrlRequest
        {
            BucketName = _bucket,
            Protocol = _s3.Config.UseHttp ? Protocol.HTTP : Protocol.HTTPS,
            Key = key.Value,
            Verb = HttpVerb.PUT,
            ContentType = contentType,
            Expires = DateTime.UtcNow.AddMinutes(UploadUrlExpiryMinutes),
        };
        return Task.FromResult(new Uri(_s3.GetPreSignedURL(request)));
    }
}
