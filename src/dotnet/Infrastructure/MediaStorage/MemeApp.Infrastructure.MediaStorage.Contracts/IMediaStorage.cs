namespace MemeApp.Infrastructure.MediaStorage.Contracts;

public interface IMediaStorage
{
    Uri GetDownloadUrl(StorageKey key, TimeSpan expiry);
    Task<Uri> GetUploadUrlAsync(StorageKey key, string contentType, CancellationToken cancellationToken);
}
