namespace MemeApp.Users.Core;

// Registered only by the explicit local account composition.
public sealed class LocalSessionAdmission(IServiceProvider services)
{
    internal async Task InitializeAsync(
        UsersDbContext db,
        Session session,
        long userId,
        CancellationToken cancellationToken)
    {
        var digest = Convert.ToHexString(session.RequireValid().Sha256Hash.Span);
        var authentication = await db.Sessions
            .ForNoKeyUpdate()
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == session.Id, cancellationToken)
            .ConfigureAwait(false);
        if (authentication is null || authentication.IsSignOutForced ||
            string.IsNullOrEmpty(authentication.AuthenticatedIdentity) || authentication.UserId != userId)
        {
            throw new InvalidOperationException("The local authenticated session could not be established.");
        }

        var generation = await db.LocalSessionGenerations
            .ForNoKeyUpdate()
            .SingleOrDefaultAsync(item => item.SessionDigest == digest, cancellationToken)
            .ConfigureAwait(false);
        var now = await db.Database
            .SqlQueryRaw<DateTime>("SELECT clock_timestamp() AS \"Value\"")
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
        if (generation is null)
        {
            generation = new DbLocalSessionGeneration { SessionDigest = digest };
            db.LocalSessionGenerations.Add(generation);
        }

        generation.UserId = userId;
        generation.Origin = now;
        generation.LastActivity = now;
        generation.Revoked = false;
        await db
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<LocalAdmissionResult> AdmitAsync(Session session, CancellationToken cancellationToken)
    {
        var digest = Convert.ToHexString(session.RequireValid().Sha256Hash.Span);
        var factory = services.GetRequiredService<IDbContextFactory<UsersDbContext>>();
        await using var db = await factory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);
        await using var transaction = await db.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        var authentication = await db.Sessions
            .ForNoKeyUpdate()
            .SingleOrDefaultAsync(item => item.Id == session.Id, cancellationToken)
            .ConfigureAwait(false);
        if (authentication is null || authentication.IsSignOutForced ||
            string.IsNullOrEmpty(authentication.AuthenticatedIdentity))
        {
            return new(LocalAdmissionStatus.NotAdmitted);
        }
        var generation = await db.LocalSessionGenerations
            .ForNoKeyUpdate()
            .SingleOrDefaultAsync(item => item.SessionDigest == digest, cancellationToken)
            .ConfigureAwait(false);
        if (generation is null || generation.Revoked || authentication.UserId != generation.UserId)
        {
            return new(LocalAdmissionStatus.NotAdmitted);
        }

        var now = await db.Database
            .SqlQueryRaw<DateTime>("SELECT clock_timestamp() AS \"Value\"")
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
        if (generation.Origin > generation.LastActivity || now < generation.LastActivity)
        {
            return new(LocalAdmissionStatus.InvalidClock);
        }
        if (now - generation.LastActivity >= TimeSpan.FromDays(30) ||
            now - generation.Origin >= TimeSpan.FromDays(90))
        {
            return new(LocalAdmissionStatus.Expired);
        }

        generation.LastActivity = now;
        await db
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);
        await transaction
            .CommitAsync(cancellationToken)
            .ConfigureAwait(false);
        var absoluteRemaining = TimeSpan.FromDays(90) - (now - generation.Origin);
        var remaining = absoluteRemaining < TimeSpan.FromDays(30) ? absoluteRemaining : TimeSpan.FromDays(30);
        return new(LocalAdmissionStatus.Admitted, generation.UserId, remaining);
    }

    public async Task RevokeAsync(Session session, CancellationToken cancellationToken)
    {
        var digest = Convert.ToHexString(session.RequireValid().Sha256Hash.Span);
        var factory = services.GetRequiredService<IDbContextFactory<UsersDbContext>>();
        await using var db = await factory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);
        await using var transaction = await db.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);
        await db.Sessions
            .ForNoKeyUpdate()
            .SingleOrDefaultAsync(item => item.Id == session.Id, cancellationToken)
            .ConfigureAwait(false);
        var generation = await db.LocalSessionGenerations
            .ForNoKeyUpdate()
            .SingleOrDefaultAsync(item => item.SessionDigest == digest, cancellationToken)
            .ConfigureAwait(false);
        if (generation is null)
        {
            return;
        }

        generation.Revoked = true;
        await db
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);
        await transaction
            .CommitAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}

public enum LocalAdmissionStatus
{
    NotAdmitted,
    InvalidClock,
    Expired,
    Admitted,
}

public sealed record LocalAdmissionResult(
    LocalAdmissionStatus Status,
    long? UserId = null,
    TimeSpan? Remaining = null);
