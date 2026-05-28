namespace MemeApp.Memes.Contracts;

public record RenameTagCommand(Session Session, TagId Id, string Name) : ICommand<Tag>;
