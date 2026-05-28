using System.ComponentModel.DataAnnotations.Schema;

namespace MemeApp.Memes.Core;

[Table("MemeTags")]
[Index(nameof(MemeId), nameof(TagId), IsUnique = true)]
internal class DbMemeTag
{
    public Guid MemeId { get; set; }
    public Guid TagId { get; set; }

    public DbMeme Meme { get; set; } = null!;
    public DbTag Tag { get; set; } = null!;
}
