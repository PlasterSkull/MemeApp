using ActualLab.Fusion.Authentication.Services;
using MemeApp.Infrastructure.Caching.Contracts;
using MemeApp.Infrastructure.Mail.Contracts;
using Microsoft.AspNetCore.Identity;

namespace MemeApp.Users.Core;

internal partial class MemeUserBackendService(
    IServiceProvider _serviceProvider,
    ICacheProvider _cache,
    IMailSender _mailSender,
    IConfirmationCodeGenerator _codeGenerator,
    IPasswordHasher<DbMemeUser> _passwordHasher,
    IDbSessionInfoRepo<UsersDbContext, DbSessionInfo, long> _sessions,
    IEnumerable<LocalSessionAdmission> _localAdmissions)
    : DbServiceBase<UsersDbContext>(_serviceProvider)
    , IMemeUserBackendService
{
    public virtual async Task<MemeUser?> GetAsync(MemeUserId id, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = await dbContext.Users
            .FindAsync([id.Value], cancellationToken)
            .ConfigureAwait(false);
        return entity?.ToModel();
    }

    public virtual async Task<bool> IsLoginAvailableAsync(Login login, CancellationToken cancellationToken)
    {
        if (!login.Validate())
        {
            return false;
        }

        var normalizedLogin = login.Normalize();
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);
        return !await dbContext.Users
            .AnyAsync(
                user => user.NormalizedLogin == normalizedLogin,
                cancellationToken)
            .ConfigureAwait(false);
    }

    public virtual async Task<bool> IsEmailAvailableAsync(Email email, CancellationToken cancellationToken)
    {
        if (!email.Validate())
        {
            return false;
        }

        var normalizedEmail = email.Normalize();
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);
        return !await dbContext.Users
            .AnyAsync(
                user => user.NormalizedEmail == normalizedEmail,
                cancellationToken)
            .ConfigureAwait(false);
    }
}
