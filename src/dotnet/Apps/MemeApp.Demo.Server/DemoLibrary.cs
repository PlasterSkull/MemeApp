using System.Text.Json;
using System.Text.Json.Nodes;
using ActualLab.Fusion;
using MemeApp.Demo.Contracts;

namespace MemeApp.Demo.Server;

public class DemoLibrary : IDemoLibrary
{
    private readonly Lock _lock = new();
    private readonly List<string> _entries;
    private readonly DemoFileStore? _store;

    public DemoLibrary(IServiceProvider services)
    {
        _store = services.GetService<DemoFileStore>();
        _entries = _store?.Load().ToList() ?? [];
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
        if (contentType is not ("image/png" or "image/jpeg" or "image/gif" or "video/mp4" or "video/webm"))
            throw new ArgumentException("Демонстрация принимает PNG, JPEG, GIF, MP4 и WebM.");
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

    public Task<bool> UpdateTags(int index, string expectedHash, string tags, CancellationToken cancellationToken = default)
    {
        if (tags is null || tags.Length > 500)
            throw new ArgumentException("Теги не должны превышать 500 символов.");
        lock (_lock)
        {
            if (index < 0 || index >= _entries.Count || EntryHash.Compute(_entries[index]) != expectedHash)
                return Task.FromResult(false);
            var entry = JsonNode.Parse(_entries[index])!.AsObject();
            entry["tags"] = tags;
            var updated = _entries.ToArray();
            updated[index] = entry.ToJsonString();
            _store?.Save(updated);
            _entries[index] = updated[index];
        }
        using (Invalidation.Begin())
            _ = List(default);
        return Task.FromResult(true);
    }
}
