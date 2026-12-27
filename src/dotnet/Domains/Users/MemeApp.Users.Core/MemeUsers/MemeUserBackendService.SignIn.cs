using System.Globalization;
using ActualLab.CommandR;
using ActualLab.Fusion.Authentication;
using PasswordVerificationResult = Microsoft.AspNetCore.Identity.PasswordVerificationResult;

namespace MemeApp.Users.Core;

internal partial class MemeUserBackendService
{
    public virtual async Task<SignInResult> SignInAsync(SignInCommand command, CancellationToken cancellationToken)
    {
        var (session, identifier, password) = command;
        var sessionDigest = GetSessionDigest(session);
        if (!password.Validate())
        {
            return new(SignInStartingStatus.InvalidCredentials);
        }

        var dbContext = await DbHub
            .CreateDbContext(true, cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);
        IQueryable<DbMemeUser> lookup;
        if (Login.Validate(identifier))
        {
            var normalizedLogin = Login
                .New(identifier)
                .Normalize();
            lookup = dbContext.Users.Where(account => account.NormalizedLogin == normalizedLogin);
        }
        else if (Email.Validate(identifier))
        {
            var normalizedEmail = Email
                .New(identifier)
                .Normalize();
            lookup = dbContext.Users.Where(account => account.NormalizedEmail == normalizedEmail);
        }
        else
        {
            return new(SignInStartingStatus.InvalidCredentials);
        }

        var candidate = await lookup
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (candidate is null)
        {
            return new(SignInStartingStatus.InvalidCredentials);
        }

        var passwordVerification = _passwordHasher.VerifyHashedPassword(
            candidate,
            candidate.PasswordHash,
            password.Value);
        if (passwordVerification == PasswordVerificationResult.Failed)
        {
            return new(SignInStartingStatus.InvalidCredentials);
        }

        var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using var transactionScope = transaction.ConfigureAwait(false);
        // Verify the snapshot under the account lock, without holding it during password hashing.
        var user = await dbContext.Users
            .ForNoKeyUpdate()
            .SingleOrDefaultAsync(
                account =>
                    account.Id == candidate.Id &&
                    account.PasswordHash == candidate.PasswordHash,
                cancellationToken)
            .ConfigureAwait(false);
        if (user is null)
        {
            return new(SignInStartingStatus.InvalidCredentials);
        }

        var purpose = user.IsEmailVerified
            ? MemeUserConfirmationPurpose.SignIn
            : MemeUserConfirmationPurpose.SignUp;
        var previousChallenges = await dbContext.ConfirmationChallenges
            .Where(previous =>
                previous.Purpose == purpose &&
                (previous.UserId == user.Id || previous.SessionDigest == sessionDigest))
            .OrderBy(previous => previous.SessionDigest)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (previousChallenges.Any(previous => previous.ExpiresAt > DateTime.UtcNow + _codeLifetime - _issueCooldown))
        {
            return new(SignInStartingStatus.TryAgainLater);
        }

        var challenge = new DbMemeUserConfirmationChallenge
        {
            SessionDigest = sessionDigest,
            Purpose = purpose,
        };
        InitializeChallenge(challenge, user.Id);
        try
        {
            // Both the account and the session may already have a challenge. Replace both
            // atomically; an old email must not work even if its verifier is still cached.
            dbContext.ConfirmationChallenges.RemoveRange(previousChallenges);
            await dbContext
                .SaveChangesAsync(cancellationToken)
                .ConfigureAwait(false);
            dbContext.ConfirmationChallenges.Add(challenge);
            await dbContext
                .SaveChangesAsync(cancellationToken)
                .ConfigureAwait(false);
            await transaction
                .CommitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (IsConcurrentChallengeChange(exception))
        {
            return new(SignInStartingStatus.TryAgainLater);
        }

        await this
            .SendConfirmationCodeAsync(
                Email.New(user.Email),
                challenge,
                cancellationToken)
            .ConfigureAwait(false);
        return new(user.IsEmailVerified
            ? SignInStartingStatus.AwaitingSignInConfirmation
            : SignInStartingStatus.AwaitingSignUpConfirmation);
    }

    [DeferredInvalidationMode(DeferredInvalidationMode.Replicated)]
    public virtual async Task ConfirmSignInAsync(ConfirmSignInCommand command, CancellationToken cancellationToken)
    {
        var (session, code) = command;
        var sessionDigest = GetSessionDigest(session);
        if (!code.Validate())
        {
            throw InvalidConfirmation();
        }

        var readContext = await DbHub
            .CreateDbContext(true, cancellationToken)
            .ConfigureAwait(false);
        await using var readScope = readContext.ConfigureAwait(false);
        var attempt = await this
            .VerifyConfirmationCodeAsync(
                readContext,
                sessionDigest,
                MemeUserConfirmationPurpose.SignIn,
                code,
                cancellationToken)
            .ConfigureAwait(false);

        var dbContext = await DbHub
            .CreateOperationDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);
        // Take locks in issuance order: account first, then its pending challenge.
        var verifiedUserId = await dbContext.Users
            .ForNoKeyUpdate()
            .Where(account =>
                account.Id == attempt.UserId &&
                account.IsEmailVerified)
            .Select(account => (long?)account.Id)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (verifiedUserId is null)
        {
            throw InvalidConfirmation();
        }
        var consumedAttempts = await dbContext.ConfirmationChallenges
            .Where(ActiveAttempt(attempt))
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
        if (consumedAttempts != 1)
        {
            throw InvalidConfirmation();
        }

        var storedSession = await _sessions
            .GetOrCreate(
                dbContext,
                session.Id,
                cancellationToken)
            .ConfigureAwait(false);
        if (storedSession.IsSignOutForced || !string.IsNullOrEmpty(storedSession.AuthenticatedIdentity))
        {
            throw InvalidConfirmation();
        }
        var userId = attempt.UserId.ToString(CultureInfo.InvariantCulture);
        var identity = new UserIdentity("memeapp-local", userId);
        var user = new User(userId, "")
            .WithIdentity(identity);
        await Commander
            .Call(
                new AuthBackend_SignIn(
                    session,
                    user,
                    identity),
                cancellationToken)
            .ConfigureAwait(false);
        var sessionMatchesAttempt = await dbContext.Sessions
            .AnyAsync(
                accountSession =>
                    accountSession.Id == session.Id &&
                    accountSession.UserId == attempt.UserId,
                cancellationToken)
            .ConfigureAwait(false);
        if (!sessionMatchesAttempt)
        {
            throw InvalidConfirmation();
        }
        var localAdmission = _localAdmissions.SingleOrDefault();
        if (localAdmission is not null)
        {
            await localAdmission
                .InitializeAsync(
                    dbContext,
                    session,
                    attempt.UserId,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
