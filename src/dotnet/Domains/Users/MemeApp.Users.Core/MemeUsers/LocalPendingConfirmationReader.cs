namespace MemeApp.Users.Core;

// Registered only by the explicit local account composition, never as an RPC service.
public sealed class LocalPendingConfirmationReader(IServiceProvider services)
{
    public async Task<IReadOnlyList<LocalPendingConfirmation>> GetAllAsync(
        Session session,
        CancellationToken cancellationToken = default)
    {
        var digest = Convert.ToHexString(session.RequireValid().Sha256Hash.Span);
        var factory = services.GetRequiredService<IDbContextFactory<UsersDbContext>>();
        await using var db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var now = DateTime.UtcNow;
        var matches = await (
            from challenge in db.ConfirmationChallenges.AsNoTracking()
            join user in db.Users.AsNoTracking() on challenge.UserId equals user.Id
            where challenge.SessionDigest == digest && challenge.AttemptsLeft > 0 && challenge.ExpiresAt > now &&
                (challenge.Purpose == MemeUserConfirmationPurpose.SignUp ||
                 challenge.Purpose == MemeUserConfirmationPurpose.SignIn)
            select new LocalPendingConfirmation(
                challenge.ChallengeId,
                challenge.ExpiresAt,
                challenge.Purpose == MemeUserConfirmationPurpose.SignUp,
                user.Email))
            .Take(2)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return matches;
    }

    public async Task<LocalPendingConfirmation?> GetAsync(
        Session session,
        bool isSignUp,
        CancellationToken cancellationToken = default)
    {
        var matches = await GetAllAsync(session, cancellationToken).ConfigureAwait(false);
        return matches.SingleOrDefault(pending => pending.IsSignUp == isSignUp);
    }
}

public sealed class LocalPendingConfirmation(Guid challengeId, DateTime expiresAt, bool isSignUp, string address)
{
    public Guid ChallengeId { get; } = challengeId;
    public DateTime ExpiresAt { get; } = expiresAt;
    public bool IsSignUp { get; } = isSignUp;
    public string Address { get; } = address;
}
