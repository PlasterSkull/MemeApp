using MessagePack;
using StronglyTypedIds;

namespace MemeApp.Users.Contracts;

[StronglyTypedId(Template.Long)]
[MessagePackFormatter(typeof(MemeUserIdMessagePackFormatter<,>))]
public readonly partial struct MemeUserId
{
    public bool IsNone => this == Empty;
}
