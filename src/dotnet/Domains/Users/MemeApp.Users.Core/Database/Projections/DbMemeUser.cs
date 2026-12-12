using ActualLab.Fusion.Authentication.Services;
using ActualLab.Time;

namespace MemeApp.Users.Core;

internal class DbMemeUser : DbUser<long>
{
    private DateTime _createdAt = SystemClock.Instance.Now;

    public string Username { get; set; } = "";
    public string NormalizedLogin { get; set; } = "";
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";
    public bool IsEmailVerified { get; set; }
    public string PasswordHash { get; set; } = "";
    public string? AvatarUrl { get; set; }
    public DateTime CreatedAt
    {
        get => _createdAt.DefaultKind(DateTimeKind.Utc);
        set => _createdAt = value.DefaultKind(DateTimeKind.Utc);
    }

    public MemeUser ToModel() =>
        new(new MemeUserId(Id),
            Username,
            Email,
            AvatarUrl,
            CreatedAt);
}
