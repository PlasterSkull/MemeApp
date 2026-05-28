namespace MemeApp.Memes.Contracts;

public record DeleteMemeCommand(Session Session, MemeId Id) : ICommand;
