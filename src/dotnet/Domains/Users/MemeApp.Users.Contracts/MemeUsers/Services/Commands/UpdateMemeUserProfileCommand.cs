namespace MemeApp.Users.Contracts;

public record UpdateMemeUserProfileCommand(
    MemeUserId Id,
    string Username,
    string Email,
    string? AvatarUrl
) : ICommand<MemeUser>;
