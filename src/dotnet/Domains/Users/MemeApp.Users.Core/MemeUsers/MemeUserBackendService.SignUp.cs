using System.Globalization;
using ActualLab.CommandR;
using ActualLab.Fusion.Authentication;
using Npgsql;

namespace MemeApp.Users.Core;

internal partial class MemeUserBackendService
{
    private static readonly TimeSpan _issueCooldown = TimeSpan.FromMinutes(1);

    public virtual async Task<SignUpResult> SignUpAsync(SignUpCommand command, CancellationToken cancellationToken)
    {
        var (session, login, email, password) = command;
        var sessionDigest = GetSessionDigest(session);
        if (!login.Validate() || !email.Validate() || !password.Validate())
        {
            throw new ArgumentException("Invalid registration details.");
        }

        var normalizedEmail = email.Normalize();
        var dbContext = await DbHub
            .CreateDbContext(true, cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);
        var normalizedLogin = login.Normalize();
        var loginOrEmailTaken = await dbContext.Users
            .AnyAsync(
                account =>
                    account.NormalizedLogin == normalizedLogin ||
                    account.NormalizedEmail == normalizedEmail,
                cancellationToken)
            .ConfigureAwait(false);
        if (loginOrEmailTaken)
        {
            return new(SignUpStartingStatus.LoginOrEmailUnavailable);
        }

        const MemeUserConfirmationPurpose RegistrationPurpose = MemeUserConfirmationPurpose.SignUp;
        var pending = await dbContext.ConfirmationChallenges
            .FindAsync([sessionDigest, RegistrationPurpose], cancellationToken)
            .ConfigureAwait(false);
        var now = DateTime.UtcNow;
        if (pending is not null && pending.ExpiresAt > now + _codeLifetime - _issueCooldown)
        {
            return new(SignUpStartingStatus.TryAgainLater);
        }

        var user = new DbMemeUser
        {
            Username = login.Value,
            Name = login.Value,
            Email = email.Value,
            NormalizedLogin = normalizedLogin,
            NormalizedEmail = normalizedEmail,
        };
        user.PasswordHash = _passwordHasher.HashPassword(user, password.Value);

        var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            try
            {
                dbContext.Users.Add(user);
                await dbContext
                    .SaveChangesAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (pending is null)
                {
                    pending = new DbMemeUserConfirmationChallenge
                    {
                        SessionDigest = sessionDigest,
                        Purpose = RegistrationPurpose,
                    };
                    dbContext.ConfirmationChallenges.Add(pending);
                }
                InitializeChallenge(pending, user.Id);
                await dbContext
                    .SaveChangesAsync(cancellationToken)
                    .ConfigureAwait(false);
                await transaction
                    .CommitAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (DbUpdateException exception) when (IsLoginOrEmailConflict(exception))
            {
                return new(SignUpStartingStatus.LoginOrEmailUnavailable);
            }
            catch (DbUpdateException exception) when (IsConcurrentChallengeChange(exception))
            {
                return new(SignUpStartingStatus.TryAgainLater);
            }
        }

        using (Invalidation.Begin())
        {
            _ = GetAsync(new MemeUserId(user.Id), default);
        }
        await this
            .SendConfirmationCodeAsync(
                email,
                pending,
                cancellationToken)
            .ConfigureAwait(false);
        return new(SignUpStartingStatus.AwaitingConfirmation);
    }

    [DeferredInvalidationMode(DeferredInvalidationMode.Replicated)]
    public virtual async Task ConfirmSignUpAsync(ConfirmSignUpCommand command, CancellationToken cancellationToken)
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
                MemeUserConfirmationPurpose.SignUp,
                code,
                cancellationToken)
            .ConfigureAwait(false);

        var dbContext = await DbHub
            .CreateOperationDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);
        // Take locks in issuance order: account first, then its pending challenge.
        var verifiedUserCount = await dbContext.Users
            .Where(account =>
                account.Id == attempt.UserId &&
                !account.IsEmailVerified)
            .ExecuteUpdateAsync(
                update => update.SetProperty(
                    account => account.IsEmailVerified,
                    true),
                cancellationToken)
            .ConfigureAwait(false);
        if (verifiedUserCount != 1)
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
        // Nested: Fusion finds the existing user by this server-derived ID and attaches the identity.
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
        // If a pre-existing identity points elsewhere, Fusion prioritizes it over User.Id.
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
        Invalidation.Defer(() =>
        {
            _ = GetAsync(new MemeUserId(attempt.UserId), default);
        });
    }

    private static bool IsLoginOrEmailConflict(DbUpdateException error) =>
        error.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: UsersDbContext.UniqueEmailIndex or UsersDbContext.UniqueLoginIndex,
        };

    private static bool IsConcurrentChallengeChange(DbUpdateException error) =>
        error.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: UsersDbContext.ChallengeSessionKey } ||
            (error is DbUpdateConcurrencyException &&
                error.Entries.Count > 0 &&
                error.Entries.All(entry => entry.Entity is DbMemeUserConfirmationChallenge));

    private static string GetSessionDigest(Session session)
    {
        if (!CommandContext.GetCurrent().IsOutermost)
        {
            throw new InvalidOperationException("Dispatch account commands as top-level local commands.");
        }
        return Convert.ToHexString(session.RequireValid().Sha256Hash.Span);
    }
}
