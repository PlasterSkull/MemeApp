using StronglyTypedIds;

namespace MemeApp.Infrastructure.MediaStorage.Contracts;

[StronglyTypedId(Template.String)]
public readonly partial struct StorageKey
{
    public bool IsNone => this == Empty;
}
