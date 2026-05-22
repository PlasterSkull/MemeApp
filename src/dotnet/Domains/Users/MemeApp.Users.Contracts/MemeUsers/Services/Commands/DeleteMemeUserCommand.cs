namespace MemeApp.Users.Contracts;

public record DeleteMemeUserCommand(MemeUserId Id) : ICommand;
