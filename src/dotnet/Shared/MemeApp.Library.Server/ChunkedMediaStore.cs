using System.Security.Cryptography;
using System.Text;
using MemeApp.Sync;

namespace MemeApp.Library.Server;

// Prototype resumable media transfer. The trusted owner must come from the server session.
// One instance must be shared for a given root; no multi-process locking or quotas.
public sealed class ChunkedMediaStore(string root, long maxBytes)
{
    private const int MaxChunkBytes = 256 * 1024;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<long> Append(string owner, Guid uploadId, long offset, byte[] chunk, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        if (uploadId == Guid.Empty || offset < 0 || chunk.Length is 0 or > MaxChunkBytes || maxBytes <= 0
            || offset > maxBytes || chunk.Length > maxBytes - offset)
            throw new ArgumentException("Invalid media chunk.");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var directory = OwnerDirectory(owner);
            var finished = await ReadMarker(directory, uploadId, cancellationToken);
            if (finished is not null)
            {
                var store = new MediaStore(directory);
                await store.Verify(finished, cancellationToken);
                await using var completed = store.OpenRead(finished);
                await VerifyOverlap(completed, offset, chunk, requireComplete: true, cancellationToken);
                return completed.Length;
            }
            await using var file = new FileStream(PartialPath(directory, uploadId), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous);
            if (file.Length > maxBytes || offset > file.Length)
                throw new InvalidOperationException("Unexpected upload offset.");
            var overlap = await VerifyOverlap(file, offset, chunk, requireComplete: false, cancellationToken);
            file.Position = file.Length;
            await file.WriteAsync(chunk.AsMemory(overlap), cancellationToken);
            await file.FlushAsync(cancellationToken);
            file.Flush(flushToDisk: true);
            return file.Length;
        }
        finally { _gate.Release(); }
    }

    public async Task<string> Finish(string owner, Guid uploadId, CancellationToken cancellationToken = default)
    {
        if (uploadId == Guid.Empty || maxBytes <= 0)
            throw new ArgumentException("Invalid upload.");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var directory = OwnerDirectory(owner);
            var existing = await ReadMarker(directory, uploadId, cancellationToken);
            var store = new MediaStore(directory);
            if (existing is not null)
            {
                await store.Verify(existing, cancellationToken);
                return existing;
            }
            var partial = PartialPath(directory, uploadId);
            string id;
            await using (var source = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous))
                id = await store.Put(source, maxBytes, cancellationToken);
            var temporary = Path.Combine(directory, $".marker-{Guid.NewGuid():N}");
            try
            {
                await using (var marker = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
                {
                    await marker.WriteAsync(Encoding.ASCII.GetBytes(id), cancellationToken);
                    await marker.FlushAsync(cancellationToken);
                    marker.Flush(flushToDisk: true);
                }
                File.Move(temporary, MarkerPath(directory, uploadId));
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            // The complete content and marker are already persisted before removing the transient copy.
            File.Delete(partial);
            return id;
        }
        finally { _gate.Release(); }
    }

    public async Task<byte[]> Read(string owner, string mediaId, long offset, int count, CancellationToken cancellationToken = default)
    {
        if (offset < 0 || count is <= 0 or > MaxChunkBytes)
            throw new ArgumentException("Invalid read range.");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var store = new MediaStore(OwnerDirectory(owner));
            await using var file = store.OpenRead(mediaId);
            if (offset > file.Length)
                throw new ArgumentOutOfRangeException(nameof(offset));
            file.Position = offset;
            var buffer = new byte[(int)Math.Min(count, file.Length - offset)];
            await file.ReadExactlyAsync(buffer, cancellationToken);
            return buffer;
        }
        finally { _gate.Release(); }
    }

    public async Task Verify(string owner, string mediaId, string contentType, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var store = new MediaStore(OwnerDirectory(owner));
            await store.Verify(mediaId, cancellationToken);
            await using var file = store.OpenRead(mediaId);
            var prefix = new byte[16];
            var count = await file.ReadAtLeastAsync(prefix, prefix.Length, throwOnEndOfStream: false, cancellationToken);
            if (!MediaSignatures.Matches(contentType, prefix.AsSpan(0, count)))
                throw new InvalidDataException("Media signature does not match the declared content type.");
        }
        finally { _gate.Release(); }
    }

    private string OwnerDirectory(string owner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var ownerKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(owner)));
        var directory = Path.Combine(root, ownerKey);
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static async Task<int> VerifyOverlap(Stream file, long offset, byte[] chunk, bool requireComplete, CancellationToken cancellationToken)
    {
        if (offset > file.Length || (requireComplete && chunk.Length > file.Length - offset))
            throw new InvalidOperationException("Unexpected upload offset.");
        var overlap = (int)Math.Min(chunk.Length, file.Length - offset);
        if (overlap == 0)
            return 0;
        var existing = new byte[overlap];
        file.Position = offset;
        await file.ReadExactlyAsync(existing, cancellationToken);
        if (!existing.AsSpan().SequenceEqual(chunk.AsSpan(0, overlap)))
            throw new InvalidOperationException("Upload retry does not match stored bytes.");
        return overlap;
    }

    private static async Task<string?> ReadMarker(string directory, Guid id, CancellationToken cancellationToken)
    {
        var marker = MarkerPath(directory, id);
        return File.Exists(marker) ? await File.ReadAllTextAsync(marker, cancellationToken) : null;
    }

    private static string PartialPath(string directory, Guid id) => Path.Combine(directory, $".upload-{id:N}");
    private static string MarkerPath(string directory, Guid id) => Path.Combine(directory, $".completed-{id:N}");
}
