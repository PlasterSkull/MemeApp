namespace MemeApp.Memes.Contracts;

public record Tag(
    TagId Id,
    MemeUserId OwnerId,
    string Name);
