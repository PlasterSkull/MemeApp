using System.Text.Json;
using ActualLab.Fusion;
using MemeApp.Demo.Contracts;

namespace MemeApp.Demo.Server;

public class DemoLibrary : IDemoLibrary
{
    private readonly Lock _lock = new();
    private readonly List<string> _entries;
    private readonly DemoFileStore? _store;

    public DemoLibrary(DemoFileStore? store = null)
    {
        _store = store;
        _entries = store?.Load().ToList() ?? [];
    }

    public virtual Task<string[]> List(CancellationToken cancellationToken = default)
    {
        lock (_lock)
            return Task.FromResult(_entries.ToArray());
    }

    public Task Add(string name, string contentType, string base64, string tags, CancellationToken cancellationToken = default)
    {
        if (name.Length > 200 || tags.Length > 500 || base64.Length > 2_800_000)
            throw new ArgumentException("Слишком большой файл или метаданные.");
        if (contentType is not ("image/png" or "image/jpeg" or "image/gif"))
            throw new ArgumentException("Демонстрация принимает PNG, JPEG и GIF.");
        var bytes = Convert.FromBase64String(base64);
        if (bytes.Length == 0 || bytes.Length > 2_000_000)
            throw new ArgumentException("Размер файла должен быть от 1 байта до 2 МБ.");
        var entry = JsonSerializer.Serialize(new { name, contentType, base64, tags });
        lock (_lock)
        {
            if (_entries.Count >= 30)
                throw new InvalidOperationException("В демоверсии не более 30 файлов.");
            var updated = _entries.Append(entry).ToArray();
            _store?.Save(updated);
            _entries.Add(entry);
        }
        using (Invalidation.Begin())
            _ = List(default);
        return Task.CompletedTask;
    }
}
