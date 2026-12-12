namespace MemeApp.Memes.Core;

internal class MemeBackendService(
    IServiceProvider _serviceProvider,
    IAuth _auth)
    : DbServiceBase<MemesDbContext>(_serviceProvider)
    , IMemeBackendService
{
    public virtual async Task<Meme?> GetAsync(Session session, MemeId id, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = await dbContext.Memes
            .Include(m => m.Tags)
            .FirstOrDefaultAsync(
                m => m.Id == id.Value,
                cancellationToken)
            .ConfigureAwait(false);
        return entity?.ToModel();
    }

    public virtual async Task<ImmutableList<Meme>> ListAsync(
        Session session,
        MemeFilter filter,
        CancellationToken cancellationToken)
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

        var query = dbContext.Memes
            .Include(m => m.Tags)
            .Where(m =>
                m.OwnerId == ownerId &&
                !m.IsDraft);

        if (filter.TagIds is { Count: > 0 } tagIds)
        {
            var tagIdValues = tagIds
                .Select(t => t.Value)
                .ToList();
            query = query.Where(m => m.Tags.Any(t => tagIdValues.Contains(t.TagId)));
        }

        var entities = await query
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities
            .Select(e => e.ToModel())
            .ToImmutableList();
    }

    public virtual async Task<ImmutableList<Meme>> ListDraftsAsync(MemeUserId ownerId, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entities = await dbContext.Memes
            .Include(m => m.Tags)
            .Where(m =>
                m.OwnerId == ownerId.Value &&
                m.IsDraft)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities
            .Select(e => e.ToModel())
            .ToImmutableList();
    }

    public virtual async Task<Meme> AddAsync(AddMemeCommand command, CancellationToken cancellationToken)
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

        var entity = new DbMeme
        {
            Id = MemeId.New().Value,
            OwnerId = ownerId,
            Title = command.Title,
            Description = command.Description,
            ContentType = command.ContentType,
            IsDraft = command.IsDraft,
            CreatedAt = DateTime.UtcNow,
        };
        dbContext.Memes.Add(entity);
        await dbContext
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        using (Invalidation.Begin())
        {
            _ = ListAsync(
                command.Session,
                new MemeFilter(),
                default);
        }

        return entity.ToModel();
    }

    public virtual async Task<Meme> UpdateAsync(UpdateMemeCommand command, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = await dbContext.Memes
            .Include(m => m.Tags)
            .FirstOrDefaultAsync(
                m => m.Id == command.Id.Value,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Meme {command.Id} not found.");

        entity.Title = command.Title;
        entity.Description = command.Description;
        entity.Tags.Clear();
        foreach (var tagId in command.Tags)
        {
            entity.Tags.Add(new DbMemeTag { MemeId = entity.Id, TagId = tagId.Value });
        }

        await dbContext
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        using (Invalidation.Begin())
        {
            _ = GetAsync(
                command.Session,
                command.Id,
                default);
            _ = ListAsync(
                command.Session,
                new MemeFilter(),
                default);
        }

        return entity.ToModel();
    }

    public virtual async Task DeleteAsync(DeleteMemeCommand command, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        await dbContext.Memes
            .Where(m => m.Id == command.Id.Value)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        using (Invalidation.Begin())
        {
            _ = GetAsync(
                command.Session,
                command.Id,
                default);
            _ = ListAsync(
                command.Session,
                new MemeFilter(),
                default);
        }
    }

    public virtual async Task AddTagsAsync(AddMemeTagsCommand command, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = await dbContext.Memes
            .Include(m => m.Tags)
            .FirstOrDefaultAsync(
                m => m.Id == command.MemeId.Value,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Meme {command.MemeId} not found.");

        var existingTagIds = entity.Tags
            .Select(t => t.TagId)
            .ToHashSet();
        foreach (var tagId in command.TagIds)
        {
            if (!existingTagIds.Contains(tagId.Value))
            {
                entity.Tags.Add(new DbMemeTag { MemeId = entity.Id, TagId = tagId.Value });
            }
        }

        await dbContext
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        using (Invalidation.Begin())
        {
            _ = GetAsync(
                command.Session,
                command.MemeId,
                default);
            _ = ListAsync(
                command.Session,
                new MemeFilter(),
                default);
        }
    }

    public virtual async Task RemoveTagsAsync(RemoveMemeTagsCommand command, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var tagIdValues = command.TagIds
            .Select(t => t.Value)
            .ToHashSet();
        await dbContext.MemeTags
            .Where(mt =>
                mt.MemeId == command.MemeId.Value &&
                tagIdValues.Contains(mt.TagId))
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        using (Invalidation.Begin())
        {
            _ = GetAsync(
                command.Session,
                command.MemeId,
                default);
            _ = ListAsync(
                command.Session,
                new MemeFilter(),
                default);
        }
    }
}
