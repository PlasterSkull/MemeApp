using ActualLab.Time;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MemeApp.Memes.Core;

[Table("Memes")]
[Index(nameof(OwnerId))]
internal class DbMeme
{
    [DbKey] public Guid Id { get; set; }
    [ConcurrencyCheck] public long Version { get; set; }

    public long OwnerId { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string ContentType { get; set; } = "";
    public bool IsDraft { get; set; }
    public DateTime CreatedAt
    {
        get => field.DefaultKind(DateTimeKind.Utc);
        set => field = value.DefaultKind(DateTimeKind.Utc);
    }

    public List<DbMemeTag> Tags { get; set; } = [];

    public Meme ToModel() => new(
        new MemeId(Id),
        new MemeUserId(OwnerId),
        Title,
        Description,
        ContentType,
        Tags
            .Select(t => new TagId(t.TagId))
            .ToImmutableList(),
        IsDraft,
        CreatedAt);
}
