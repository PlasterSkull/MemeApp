namespace MemeApp.Memes.Core;

internal class TagBackendService(IServiceProvider _serviceProvider, IAuth _auth)
    : DbServiceBase<MemesDbContext>(_serviceProvider)
    , ITagBackendService
{
    public virtual async Task<Tag?> GetAsync(Session session, TagId id, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = await dbContext.Tags
            .FindAsync([id.Value], cancellationToken)
            .ConfigureAwait(false);
        return entity?.ToModel();
    }

    public virtual async Task<ImmutableList<Tag>> ListAsync(Session session, CancellationToken cancellationToken)
    {
        var user = await _auth
            .GetUser(session, cancellationToken)
            .ConfigureAwait(false);
        User.MustBeAuthenticated.Check(user, nameof(user));
        var ownerId = long.Parse(user.Id);

        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entities = await dbContext.Tags
            .Where(t => t.OwnerId == ownerId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return entities
            .Select(e => e.ToModel())
            .ToImmutableList();
    }

    public virtual async Task<Tag> AddAsync(AddTagCommand command, CancellationToken cancellationToken)
    {
        var user = await _auth
            .GetUser(command.Session, cancellationToken)
            .ConfigureAwait(false);
        User.MustBeAuthenticated.Check(user, nameof(user));
        var ownerId = long.Parse(user.Id);

        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = new DbTag { Id = TagId.New().Value, OwnerId = ownerId, Name = command.Name };
        dbContext.Tags.Add(entity);
        await dbContext
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        using (Invalidation.Begin())
        {
            _ = ListAsync(command.Session, default);
        }

        return entity.ToModel();
    }

    public virtual async Task<Tag> RenameAsync(RenameTagCommand command, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = await dbContext.Tags
            .FindAsync([command.Id.Value], cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Tag {command.Id} not found.");

        entity.Name = command.Name;
        await dbContext
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        using (Invalidation.Begin())
        {
            _ = GetAsync(
                command.Session,
                command.Id,
                default);
            _ = ListAsync(command.Session, default);
        }

        return entity.ToModel();
    }

    public virtual async Task DeleteAsync(DeleteTagCommand command, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        await dbContext.Tags
            .Where(t => t.Id == command.Id.Value)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        using (Invalidation.Begin())
        {
            _ = GetAsync(
                command.Session,
                command.Id,
                default);
            _ = ListAsync(command.Session, default);
        }
    }
}
