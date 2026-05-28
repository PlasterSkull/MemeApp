namespace MemeApp.Memes.Contracts;

public record DeleteTagCommand(Session Session, TagId Id) : ICommand;
