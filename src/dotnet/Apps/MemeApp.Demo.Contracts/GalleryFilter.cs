namespace MemeApp.Demo.Contracts;

public enum GalleryMediaType
{
    All,
    Photo,
    Gif,
    Video,
}

public static class GalleryFilter
{
    public static bool Matches(string? contentType, string tags, string query, GalleryMediaType type) =>
        TagSearch.Matches(tags, query) && type switch
        {
            GalleryMediaType.All => true,
            GalleryMediaType.Photo => contentType is "image/png" or "image/jpeg",
            GalleryMediaType.Gif => contentType is "image/gif",
            GalleryMediaType.Video => contentType is "video/mp4" or "video/webm",
            _ => false,
        };
}
