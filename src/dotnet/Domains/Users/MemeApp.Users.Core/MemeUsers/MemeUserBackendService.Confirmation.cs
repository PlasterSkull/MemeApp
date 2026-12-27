using System.Globalization;
using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;

namespace MemeApp.Users.Core;

internal partial class MemeUserBackendService
{
    private static readonly TimeSpan _codeLifetime = TimeSpan.FromMinutes(10);
    private const int MaxCodeAttempts = 5;

    private static void InitializeChallenge(DbMemeUserConfirmationChallenge challenge, long userId)
    {
        challenge.UserId = userId;
        challenge.ChallengeId = Guid.NewGuid();
        challenge.ExpiresAt = DateTime.UtcNow + _codeLifetime;
        challenge.AttemptsLeft = MaxCodeAttempts;
    }

    private async Task SendConfirmationCodeAsync(
        Email email,
        DbMemeUserConfirmationChallenge challenge,
        CancellationToken cancellationToken)
    {
        var digits = RandomNumberGenerator
            .GetInt32(10_000)
            .ToString("D4", CultureInfo.InvariantCulture);
        var code = ConfirmationCode.New(digits);
        // A failed delivery must not activate a code. A cache outage leaves the attempt unusable.
        await _mailSender
            .SendCodeAsync(
                email,
                code,
                challenge.ChallengeId,
                cancellationToken)
            .ConfigureAwait(false);
        await _cache
            .SetAsync(
                CacheKeys.Verifier(challenge.ChallengeId),
                ComputeVerifier(code),
                _codeLifetime,
                cancellationToken)
            .ConfigureAwait(false);
        await _mailSender
            .MarkCodeReadyAsync(challenge.ChallengeId, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<DbMemeUserConfirmationChallenge> VerifyConfirmationCodeAsync(
        UsersDbContext readContext,
        string sessionDigest,
        MemeUserConfirmationPurpose purpose,
        ConfirmationCode code,
        CancellationToken cancellationToken)
    {
        var attempt = await readContext.ConfirmationChallenges
            .Where(ActiveChallenges(sessionDigest, purpose))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false) ?? throw InvalidConfirmation();
        var expected = await _cache
            .GetAsync<byte[]>(CacheKeys.Verifier(attempt.ChallengeId), cancellationToken)
            .ConfigureAwait(false);
        if (expected is null)
        {
            throw InvalidConfirmation();
        }
        if (!CryptographicOperations.FixedTimeEquals(expected, ComputeVerifier(code)))
        {
            // Independent statement: rejecting the command must not roll back a spent guess.
            var updatedAttempts = await readContext.ConfirmationChallenges
                .Where(ActiveAttempt(attempt))
                .Where(challenge => challenge.AttemptsLeft > 1)
                .ExecuteUpdateAsync(
                    update => update.SetProperty(
                        challenge => challenge.AttemptsLeft,
                        challenge => challenge.AttemptsLeft - 1),
                    cancellationToken)
                .ConfigureAwait(false);
            if (updatedAttempts == 1)
            {
                throw new ConfirmationCodeRejectedException();
            }

            var exhaustedAttempts = await readContext.ConfirmationChallenges
                .Where(ActiveAttempt(attempt))
                .Where(challenge => challenge.AttemptsLeft == 1)
                .ExecuteUpdateAsync(
                    update => update.SetProperty(challenge => challenge.AttemptsLeft, 0),
                    cancellationToken)
                .ConfigureAwait(false);
            if (exhaustedAttempts == 1)
            {
                throw new ConfirmationAttemptsExhaustedException();
            }

            throw InvalidConfirmation();
        }
        return attempt;
    }

    private static Expression<Func<DbMemeUserConfirmationChallenge, bool>> ActiveChallenges(
        string sessionDigest,
        MemeUserConfirmationPurpose purpose,
        DbMemeUserConfirmationChallenge? issuance = null)
    {
        var challengeId = issuance?.ChallengeId;
        var userId = issuance?.UserId;
        return challenge =>
            challenge.SessionDigest == sessionDigest &&
            challenge.Purpose == purpose &&
            challenge.AttemptsLeft > 0 &&
            challenge.ExpiresAt > DateTime.UtcNow &&
            (challengeId == null || (challenge.ChallengeId == challengeId && challenge.UserId == userId));
    }

    private static Expression<Func<DbMemeUserConfirmationChallenge, bool>> ActiveAttempt(
        DbMemeUserConfirmationChallenge attempt) =>
        ActiveChallenges(
            attempt.SessionDigest,
            attempt.Purpose,
            attempt);

    private static byte[] ComputeVerifier(ConfirmationCode code) =>
        SHA256.HashData(Encoding.ASCII.GetBytes(code.Value));

    private static InvalidOperationException InvalidConfirmation() => new("Invalid or expired confirmation code.");
}
