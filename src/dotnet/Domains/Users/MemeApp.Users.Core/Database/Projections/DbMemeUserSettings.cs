namespace MemeApp.Users.Core;

internal class DbMemeUserSettings
{
    public long MemeUserId { get; set; }
    public Theme Theme { get; set; }

    public MemeUserSettings ToModel() => new(
        new MemeUserId(MemeUserId),
        Theme
    );
}
