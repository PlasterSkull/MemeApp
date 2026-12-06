using System.Security.Cryptography;
using System.Text;
using MemeApp.Sync;

var directory = Path.Combine(Path.GetTempPath(), $"meme-recovery-{Guid.NewGuid():N}");
Directory.CreateDirectory(directory);
try
{
    var store = new MediaStore(directory);
    var valid = Encoding.UTF8.GetBytes("server original");
    var corrupt = Encoding.UTF8.GetBytes("local damaged bytes");
    var id = Convert.ToHexString(SHA256.HashData(valid)).ToLowerInvariant();
    var destination = Path.Combine(directory, id);
    var staged = Path.Combine(directory, ".staged");
    var offline = Path.Combine(directory, "offline-only");
    await File.WriteAllBytesAsync(destination, corrupt);
    await File.WriteAllTextAsync(offline, "keep offline bytes");
    await File.WriteAllTextAsync(staged, "bad server copy");
    try
    {
        await store.InstallServerCopy(id, staged);
        throw new Exception("Invalid download was accepted.");
    }
    catch (InvalidDataException) { }
    if (!(await File.ReadAllBytesAsync(destination)).SequenceEqual(corrupt) || !File.Exists(staged))
        throw new Exception("Failed recovery changed existing data.");
    await File.WriteAllBytesAsync(staged, valid);
    await store.InstallServerCopy(id, staged);
    await store.Verify(id);
    var backups = Directory.GetFiles(directory, $".quarantine-{id}-*");
    if (backups.Length != 1 || !(await File.ReadAllBytesAsync(backups[0])).SequenceEqual(corrupt))
        throw new Exception("Original bytes were not retained.");
    if (await File.ReadAllTextAsync(offline) != "keep offline bytes")
        throw new Exception("Offline data changed.");
    Console.WriteLine("Media recovery smoke passed.");
}
finally
{
    Directory.Delete(directory, recursive: true);
}
