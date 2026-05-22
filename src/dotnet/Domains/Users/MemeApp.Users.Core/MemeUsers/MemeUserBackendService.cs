namespace MemeApp.Users.Core;

internal class MemeUserBackendService(IServiceProvider _serviceProvider)
    : DbServiceBase<UsersDbContext>(_serviceProvider)
    , IMemeUserBackendService
{
    public virtual async Task<MemeUser?> GetAsync(MemeUserId id, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub.CreateDbContext(cancellationToken).ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = await dbContext.Users
            .FindAsync([id.Value], cancellationToken)
            .ConfigureAwait(false);
        return entity?.ToModel();
    }

    public virtual async Task<MemeUser> UpdateProfileAsync(UpdateMemeUserProfileCommand command, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub.CreateDbContext(cancellationToken).ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = await dbContext.Users.FindAsync([command.Id.Value], cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"MemeUser {command.Id.Value} not found.");

        entity.Username = command.Username;
        entity.Email = command.Email;
        entity.AvatarUrl = command.AvatarUrl;

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        using (Invalidation.Begin())
        {
            _ = GetAsync(command.Id, default);
        }

        return entity.ToModel();
    }

    public virtual async Task DeleteAsync(DeleteMemeUserCommand command, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub.CreateDbContext(cancellationToken).ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        await dbContext.Users
            .Where(x => x.Id == command.Id.Value)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);

        using (Invalidation.Begin())
        {
            _ = GetAsync(command.Id, default);
        }
    }
}
