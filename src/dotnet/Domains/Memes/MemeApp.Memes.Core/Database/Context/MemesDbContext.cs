namespace MemeApp.Memes.Core;

internal class MemesDbContext(DbContextOptions<MemesDbContext> _options)
    : DbContextBase(_options)
{
    #region Fields

    private const string _defaultSchema = "memes_schema";

    #endregion

    #region Entities

    public DbSet<DbMeme> Memes { get; protected set; } = null!;
    public DbSet<DbTag> Tags { get; protected set; } = null!;
    public DbSet<DbMemeTag> MemeTags { get; protected set; } = null!;

    #endregion

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema(_defaultSchema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DatabaseModule).Assembly);
    }
}
