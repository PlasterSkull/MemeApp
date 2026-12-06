namespace MemeApp.Library.Server;

// Fast container signature check only; it is not a decoder or malware scanner.
public static class MediaSignatures
{
    public static bool Matches(string contentType, ReadOnlySpan<byte> prefix) => contentType switch
    {
        "image/png" => prefix.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
        "image/jpeg" => prefix.StartsWith(new byte[] { 255, 216, 255 }),
        "image/gif" => prefix.StartsWith("GIF87a"u8) || prefix.StartsWith("GIF89a"u8),
        "video/mp4" => prefix.Length >= 8 && prefix.Slice(4, 4).SequenceEqual("ftyp"u8),
        "video/webm" => prefix.StartsWith(new byte[] { 0x1a, 0x45, 0xdf, 0xa3 }),
        _ => false,
    };
}
