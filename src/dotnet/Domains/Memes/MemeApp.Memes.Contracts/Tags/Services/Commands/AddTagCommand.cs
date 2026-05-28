namespace MemeApp.Memes.Contracts;

public record AddTagCommand(Session Session, string Name) : ICommand<Tag>;
