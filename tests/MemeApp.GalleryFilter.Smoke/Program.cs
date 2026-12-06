using MemeApp.Demo.Contracts;

var samples = new (string? Type, string Tags)[]
{
    ("image/png", "cat,fun"),
    ("image/jpeg", "cat"),
    ("image/gif", "CAT,fun"),
    ("video/mp4", "cat,fun"),
    ("video/webm", "fun"),
    (null, "cat,fun"),
    ("image/svg+xml", "cat,fun"),
};

void Expect(GalleryMediaType type, string query, params int[] expected)
{
    var actual = samples.Select((x, i) => (x, i))
        .Where(x => GalleryFilter.Matches(x.x.Type, x.x.Tags, query, type))
        .Select(x => x.i).ToArray();
    if (!actual.SequenceEqual(expected))
        throw new Exception($"{type}, {query}: {string.Join(",", actual)}");
}

Expect(GalleryMediaType.All, "", 0, 1, 2, 3, 4, 5, 6);
Expect(GalleryMediaType.Photo, "", 0, 1);
Expect(GalleryMediaType.Gif, "", 2);
Expect(GalleryMediaType.Video, "", 3, 4);
Expect(GalleryMediaType.All, "cat,fun", 0, 2, 3, 5, 6);
Expect(GalleryMediaType.Photo, "cat,fun", 0);
Expect(GalleryMediaType.Gif, "cat,FUN", 2);
Expect(GalleryMediaType.Video, "cat,fun", 3);
Expect(GalleryMediaType.Video, "missing");
Console.WriteLine("PASS: MIME categories, unknown metadata, all-tag AND and empty results");
