namespace MemeApp.Users.Core;

// Local-development admission state; a digest is not a session credential.
internal sealed class DbLocalSessionGeneration
{
    public string SessionDigest { get; set; } = "";
    public long UserId { get; set; }
    public DateTime Origin { get; set; }
    public DateTime LastActivity { get; set; }
    public bool Revoked { get; set; }
}
