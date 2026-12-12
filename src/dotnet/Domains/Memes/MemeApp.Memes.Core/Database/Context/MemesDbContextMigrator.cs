namespace MemeApp.Memes.Core;

internal sealed class MemesDbContextMigrator(IDbContextFactory<MemesDbContext> _dbContextFactory)
{
    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        var db = await _dbContextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);
        await using var _ = db.ConfigureAwait(false);

        await db.Database
            .MigrateAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
