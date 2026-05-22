using StronglyTypedIds;

namespace MemeApp.Users.Contracts;

[StronglyTypedId(Template.Long)]
public readonly partial struct MemeUserId
{
    public bool IsNone => this == Empty;
}
