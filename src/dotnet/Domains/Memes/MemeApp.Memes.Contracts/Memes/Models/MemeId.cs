using StronglyTypedIds;

namespace MemeApp.Memes.Contracts;

[StronglyTypedId(Template.Guid)]
public readonly partial struct MemeId
{
    public bool IsNone => this == Empty;
}
