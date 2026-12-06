using System.Security.Cryptography;

namespace MemeApp.Sync;

// Content-addressed local originals. Paths must be in the app-private account directory.
// This does not encrypt data or provide server-side access control.
public sealed class MediaStore
{
    private readonly string _directory;

    public MediaStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
        Directory.CreateDirectory(directory);
    }

    public async Task<string> Put(Stream source, long maxBytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (maxBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        var temporary = Path.Combine(_directory, $".incoming-{Guid.NewGuid():N}");
        try
        {
            long size = 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                var buffer = new byte[81920];
                int count;
                while ((count = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (count > maxBytes - size)
                        throw new InvalidDataException("Media exceeds the configured limit.");
                    size += count;
                    hash.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                }
                if (size == 0)
                    throw new InvalidDataException("Media cannot be empty.");
                await output.FlushAsync(cancellationToken);
                output.Flush(flushToDisk: true);
            }
            var id = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            var destination = PathFor(id);
            try
            {
                File.Move(temporary, destination);
            }
            catch (IOException) when (File.Exists(destination))
            {
                // Never silently accept a corrupt existing object.
                await Verify(id, cancellationToken);
            }
            return id;
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    public async Task Verify(string id, CancellationToken cancellationToken = default)
    {
        await using var file = new FileStream(PathFor(id), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken)).ToLowerInvariant();
        if (!StringComparer.Ordinal.Equals(actual, id))
            throw new InvalidDataException("Stored media is corrupt.");
    }

    public Stream OpenRead(string id) => new FileStream(PathFor(id), FileMode.Open, FileAccess.Read, FileShare.Read);

    private string PathFor(string id)
    {
        if (id is null || id.Length != 64 || id.Any(x => !((x >= '0' && x <= '9') || (x >= 'a' && x <= 'f'))))
            throw new ArgumentException("Invalid media identifier.", nameof(id));
        return Path.Combine(_directory, id);
    }
}
