namespace MemeApp.Memes.Contracts;

public record AddMemeCommand(
    Session Session,
    string Title,
    string? Description,
    string ContentType,
    bool IsDraft
) : ICommand<Meme>;
