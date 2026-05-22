namespace MemeApp.Users.Contracts;

public record MemeUser(
    MemeUserId Id,
    string Username,
    string Email,
    string? AvatarUrl,
    DateTimeOffset CreatedAt);
