namespace MemeApp.Users.Core;

internal class MemeUserSettingsBackendService(IServiceProvider _serviceProvider)
    : DbServiceBase<UsersDbContext>(_serviceProvider)
    , IMemeUserSettingsBackendService
{
    public virtual async Task<MemeUserSettings?> GetAsync(MemeUserId memeUserId, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = await dbContext.UserSettings
            .FindAsync([memeUserId.Value], cancellationToken)
            .ConfigureAwait(false);
        return entity?.ToModel();
    }

    public virtual async Task<MemeUserSettings> UpdateAsync(
        UpdateMemeUserSettingsCommand command,
        CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = await dbContext.UserSettings
            .FindAsync([command.MemeUserId.Value], cancellationToken)
            .ConfigureAwait(false);
        if (entity is null)
        {
            entity = new DbMemeUserSettings { MemeUserId = command.MemeUserId.Value };
            dbContext.UserSettings.Add(entity);
        }

        entity.Theme = command.Theme;
        await dbContext
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        using (Invalidation.Begin())
        {
            _ = GetAsync(command.MemeUserId, default);
        }

        return entity.ToModel();
    }
}
