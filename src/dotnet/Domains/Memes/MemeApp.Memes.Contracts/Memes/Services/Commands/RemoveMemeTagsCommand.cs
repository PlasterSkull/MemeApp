namespace MemeApp.Memes.Contracts;

public record RemoveMemeTagsCommand(
    Session Session,
    MemeId MemeId,
    IReadOnlyList<TagId> TagIds
) : ICommand;
