using System.Security.Cryptography;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace MemeApp.Apps.Mobile;

// Exposes only media explicitly registered for the currently open test account.
// The capability is not a security boundary against a compromised app or same-user process.
public sealed class LocalMediaWebView : BlazorWebView
{
    public LocalMediaWebView() => WebResourceRequested += OnWebResourceRequested;

    public override IFileProvider CreateFileProvider(string contentRootDir)
        => new CompositeFileProvider(new PrototypeMediaProvider(), base.CreateFileProvider(contentRootDir));

    private static void OnWebResourceRequested(object? sender, WebViewWebResourceRequestedEventArgs args)
    {
        if (args.Uri.Scheme != "https" || args.Uri.Host is not ("0.0.0.1" or "0.0.0.0")
            || !args.Uri.AbsolutePath.StartsWith("/__meme_media/", StringComparison.Ordinal))
            return;
        args.Handled = true;
        var file = new PrototypeMediaProvider().GetFileInfo(args.Uri.AbsolutePath);
        if (!file.Exists || args.Method is not ("GET" or "HEAD"))
        {
            args.SetResponse(404, "Not Found");
            return;
        }
        try
        {
        var size = file.Length;
        if (size < 0)
        {
            args.SetResponse(404, "Not Found");
            return;
        }
        long start = 0, end = size - 1;
        var partial = args.Headers.TryGetValue("Range", out var rangeText);
        if (partial && !TryRange(rangeText!, size, out start, out end))
        {
            args.SetResponse(416, "Range Not Satisfiable",
                new Dictionary<string, string> { ["Content-Range"] = $"bytes */{size}" }, (Stream?)null);
            return;
        }
        var count = size == 0 ? 0 : end - start + 1;
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = ContentType(file.Name),
            ["Content-Length"] = count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Accept-Ranges"] = "bytes",
            ["Cache-Control"] = "no-store",
            ["X-Content-Type-Options"] = "nosniff",
        };
        if (partial)
            headers["Content-Range"] = $"bytes {start}-{end}/{size}";
        Stream? stream = args.Method == "HEAD" ? null : new MediaSliceStream(file.CreateReadStream(), start, count);
        args.SetResponse(partial ? 206 : 200, partial ? "Partial Content" : "OK", headers, stream);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The file may disappear or become unreadable between registration and request.
            args.SetResponse(404, "Not Found");
        }
    }

    private static bool TryRange(string value, long size, out long start, out long end)
    {
        start = 0;
        end = 0;
        if (size <= 0 || !RangeHeaderValue.TryParse(value, out var range) || range.Unit != "bytes" || range.Ranges.Count != 1)
            return false;
        var item = range.Ranges.Single();
        if (item.From is long from)
        {
            if (from >= size)
                return false;
            start = from;
            end = Math.Min(item.To ?? size - 1, size - 1);
            return end >= start;
        }
        if (item.To is not long suffix || suffix <= 0)
            return false;
        start = Math.Max(0, size - suffix);
        end = size - 1;
        return true;
    }

    private static string ContentType(string name) => Path.GetExtension(name) switch
    {
        ".png" => "image/png",
        ".jpg" => "image/jpeg",
        ".gif" => "image/gif",
        ".mp4" => "video/mp4",
        ".webm" => "video/webm",
        _ => "application/octet-stream",
    };

    private sealed class MediaSliceStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _start;
        private readonly long _length;

        public MediaSliceStream(Stream inner, long start, long length)
        {
            _inner = inner;
            _start = start;
            _length = length;
            _inner.Position = start;
        }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position { get => _inner.Position - _start; set => Seek(value, SeekOrigin.Begin); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, (int)Math.Min(count, _length - Position));
        public override int Read(Span<byte> buffer) => _inner.Read(buffer[..(int)Math.Min(buffer.Length, _length - Position)]);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => _inner.ReadAsync(buffer[..(int)Math.Min(buffer.Length, _length - Position)], cancellationToken);
        public override long Seek(long offset, SeekOrigin origin)
        {
            var position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => checked(Position + offset), SeekOrigin.End => checked(_length + offset), _ => throw new ArgumentOutOfRangeException(nameof(origin)) };
            if (position < 0 || position > _length)
                throw new IOException("Seek is outside the media slice.");
            _inner.Position = _start + position;
            return position;
        }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
        public override async ValueTask DisposeAsync() { await _inner.DisposeAsync(); GC.SuppressFinalize(this); }
    }
}

public sealed class PrototypeMediaProvider : IFileProvider
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal);
    private static string? _capability;
    private static string? _directory;

    public static void Open(string directory)
    {
        lock (Gate)
        {
            Files.Clear();
            _directory = Path.GetFullPath(directory);
            _capability = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        }
    }

    public static string Register(string id, string contentType)
    {
        var extension = contentType switch
        {
            "image/png" => ".png",
            "image/jpeg" => ".jpg",
            "image/gif" => ".gif",
            "video/mp4" => ".mp4",
            "video/webm" => ".webm",
            _ => throw new ArgumentException("Unsupported media type.", nameof(contentType)),
        };
        if (id.Length != 64 || id.Any(x => !((x >= '0' && x <= '9') || (x >= 'a' && x <= 'f'))))
            throw new ArgumentException("Invalid media identifier.", nameof(id));
        lock (Gate)
        {
            if (_directory is null || _capability is null)
                throw new InvalidOperationException("No test account is open.");
            var key = $"__meme_media/{_capability}/{id}{extension}";
            Files[key] = Path.Combine(_directory, id);
            return "/" + key;
        }
    }

    public static void Close()
    {
        lock (Gate)
        {
            Files.Clear();
            _directory = null;
            _capability = null;
        }
    }

    public IFileInfo GetFileInfo(string subpath)
    {
        lock (Gate)
        {
            var key = subpath.TrimStart('/');
            return Files.TryGetValue(key, out var path)
                ? new RegisteredFile(path, Path.GetFileName(key))
                : new NotFoundFileInfo(subpath);
        }
    }

    public IDirectoryContents GetDirectoryContents(string subpath) => NotFoundDirectoryContents.Singleton;
    public IChangeToken Watch(string filter) => NullChangeToken.Singleton;

    private sealed class RegisteredFile(string path, string name) : IFileInfo
    {
        private readonly FileInfo _file = new(path);
        public bool Exists => _file.Exists;
        public long Length => _file.Exists ? _file.Length : -1;
        public string? PhysicalPath => null;
        public string Name => name;
        public DateTimeOffset LastModified => _file.Exists ? _file.LastWriteTimeUtc : DateTimeOffset.UnixEpoch;
        public bool IsDirectory => false;
        public Stream CreateReadStream() => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }
}
