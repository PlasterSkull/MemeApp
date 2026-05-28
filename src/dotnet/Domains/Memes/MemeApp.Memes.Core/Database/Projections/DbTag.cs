using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MemeApp.Memes.Core;

[Table("Tags")]
[Index(nameof(OwnerId))]
internal class DbTag
{
    [DbKey] public Guid Id { get; set; }
    [ConcurrencyCheck] public long Version { get; set; }

    public long OwnerId { get; set; }
    public string Name { get; set; } = "";

    public List<DbMemeTag> Memes { get; set; } = [];

    public Tag ToModel() => new(new TagId(Id), new MemeUserId(OwnerId), Name);
}
