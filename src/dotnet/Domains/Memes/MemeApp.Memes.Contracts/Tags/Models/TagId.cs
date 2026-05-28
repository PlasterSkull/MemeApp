using StronglyTypedIds;

namespace MemeApp.Memes.Contracts;

[StronglyTypedId(Template.Guid)]
public readonly partial struct TagId
{
    public bool IsNone => this == Empty;
}
