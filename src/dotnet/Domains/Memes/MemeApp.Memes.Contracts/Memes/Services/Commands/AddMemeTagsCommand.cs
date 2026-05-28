namespace MemeApp.Memes.Contracts;

public record AddMemeTagsCommand(
    Session Session,
    MemeId MemeId,
    IReadOnlyList<TagId> TagIds
) : ICommand;
