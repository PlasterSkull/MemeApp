using ActualLab.Fusion.Authentication.Services;

namespace MemeApp.Users.Core;

internal class UsersDbContext(DbContextOptions<UsersDbContext> _options)
    : DbContextBase(_options)
{
    #region Domain

    public DbSet<DbMemeUser> Users { get; protected set; } = null!;
    public DbSet<DbMemeUserSettings> UserSettings { get; protected set; } = null!;
    public DbSet<DbUserIdentity<long>> UserIdentities { get; protected set; } = null!;
    public DbSet<DbSessionInfo> Sessions { get; protected set; } = null!;

    #endregion

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DatabaseModule).Assembly);
    }
}
