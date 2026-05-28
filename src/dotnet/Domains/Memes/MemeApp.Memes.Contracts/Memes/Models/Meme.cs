namespace MemeApp.Memes.Contracts;

public record Meme(
    MemeId Id,
    MemeUserId OwnerId,
    string Title,
    string? Description,
    string ContentType,
    ImmutableList<TagId> Tags,
    bool IsDraft,
    DateTimeOffset CreatedAt)
{
    public StorageKey StorageKey => new($"memes/{Id.Value}");
}
