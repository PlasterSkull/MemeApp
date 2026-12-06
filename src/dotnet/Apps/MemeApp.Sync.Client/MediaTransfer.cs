using System.Security.Cryptography;
using MemeApp.Local.Contracts;
using MemeApp.Sync;

namespace MemeApp.Sync.Client;

// Prototype client transfer; account-specific private directory is chosen by its caller.
public sealed class MediaTransfer(ILocalLibraryApi api, string directory, long maxBytes)
{
    private const int ChunkSize = 128 * 1024;

    public async Task<string> Upload(string token, Guid uploadId, Stream source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (uploadId == Guid.Empty || maxBytes <= 0)
            throw new ArgumentException("Invalid upload.");
        long offset = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[ChunkSize];
        int count;
        while ((count = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (count > maxBytes - offset)
                throw new InvalidDataException("Media exceeds the configured limit.");
            hash.AppendData(buffer, 0, count);
            var acknowledged = await api.UploadChunk(token, uploadId, offset, buffer.AsSpan(0, count).ToArray(), cancellationToken);
            if (acknowledged < offset + count || acknowledged > maxBytes)
                throw new InvalidDataException("Invalid server upload acknowledgement.");
            offset += count;
        }
        if (offset == 0)
            throw new InvalidDataException("Media cannot be empty.");
        var expected = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        var actual = await api.FinishUpload(token, uploadId, cancellationToken);
        if (!StringComparer.Ordinal.Equals(expected, actual))
            throw new InvalidDataException("Uploaded content does not match local media.");
        return actual;
    }

    public async Task Download(string token, string mediaId, CancellationToken cancellationToken = default, bool recoverCorrupt = false)
    {
        if (maxBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        if (mediaId is null || mediaId.Length != 64 || mediaId.Any(x => !((x >= '0' && x <= '9') || (x >= 'a' && x <= 'f'))))
            throw new ArgumentException("Invalid media identifier.", nameof(mediaId));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $".download-{Guid.NewGuid():N}");
        try
        {
            long offset = 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                while (true)
                {
                    var chunk = await api.ReadMedia(token, mediaId, offset, ChunkSize, cancellationToken);
                    if (chunk is null || chunk.Length > ChunkSize || chunk.Length > maxBytes - offset)
                        throw new InvalidDataException("Invalid server media chunk.");
                    if (chunk.Length == 0)
                        break;
                    hash.AppendData(chunk);
                    await file.WriteAsync(chunk, cancellationToken);
                    offset += chunk.Length;
                }
                if (offset == 0)
                    throw new InvalidDataException("Media cannot be empty.");
                await file.FlushAsync(cancellationToken);
                file.Flush(flushToDisk: true);
            }
            if (!StringComparer.Ordinal.Equals(Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant(), mediaId))
                throw new InvalidDataException("Downloaded media digest mismatch.");
            var store = new MediaStore(directory);
            if (recoverCorrupt)
                await store.InstallServerCopy(mediaId, path, cancellationToken);
            else
            {
                await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);
                var actual = await store.Put(input, maxBytes, cancellationToken);
                if (!StringComparer.Ordinal.Equals(actual, mediaId))
                    throw new InvalidDataException("Downloaded media digest mismatch.");
            }
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
