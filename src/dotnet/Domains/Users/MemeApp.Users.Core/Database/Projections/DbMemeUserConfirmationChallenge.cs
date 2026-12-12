namespace MemeApp.Users.Core;

internal sealed class DbMemeUserConfirmationChallenge
{
    public MemeUserConfirmationPurpose Purpose { get; set; }
    // Opaque lookup key for the initiating session, not a Fusion session credential.
    public string SessionDigest { get; set; } = "";
    public Guid ChallengeId { get; set; }
    public long UserId { get; set; }
    public DateTime ExpiresAt { get; set; }
    public int AttemptsLeft { get; set; }
}
