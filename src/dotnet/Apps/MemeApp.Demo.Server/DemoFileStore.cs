using System.Text.Json;

namespace MemeApp.Demo.Server;

// Single-process, opt-in demo storage. This is not a user isolation boundary.
public sealed class DemoFileStore : IDisposable
{
    private readonly string _path;
    private readonly FileStream _lease;

    public DemoFileStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "demo-library.json");
        _lease = new FileStream(Path.Combine(directory, "demo-library.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public string[] Load()
    {
        if (!File.Exists(_path))
            return [];
        return JsonSerializer.Deserialize<string[]>(File.ReadAllText(_path))
            ?? throw new InvalidDataException("Invalid demo library.");
    }

    public void Save(string[] entries)
    {
        var temporaryPath = Path.Combine(Path.GetDirectoryName(_path)!, $".demo-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, entries);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    public void Dispose() => _lease.Dispose();
}
