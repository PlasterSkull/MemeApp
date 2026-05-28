namespace MemeApp.Memes.Contracts;

public record UpdateMemeCommand(
    Session Session,
    MemeId Id,
    string Title,
    string? Description,
    IReadOnlyList<TagId> Tags
) : ICommand<Meme>;
