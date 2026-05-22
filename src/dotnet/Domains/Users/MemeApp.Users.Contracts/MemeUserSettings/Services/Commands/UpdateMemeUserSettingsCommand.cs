namespace MemeApp.Users.Contracts;

public record UpdateMemeUserSettingsCommand(
    MemeUserId MemeUserId,
    Theme Theme
) : ICommand<MemeUserSettings>;
