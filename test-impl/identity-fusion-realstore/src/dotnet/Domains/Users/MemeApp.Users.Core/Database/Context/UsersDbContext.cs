using ActualLab.Fusion.Authentication.Services;

namespace MemeApp.Users.Core;

internal class UsersDbContext(DbContextOptions<UsersDbContext> _options)
    : DbContextBase(_options)
{
    #region Fields

    private const string _defaultSchema = "users_schema";

    #endregion

    #region Entities

    public DbSet<DbMemeUser> Users { get; protected set; } = null!;
    public DbSet<DbMemeUserSettings> UserSettings { get; protected set; } = null!;
    public DbSet<DbUserIdentity<long>> UserIdentities { get; protected set; } = null!;
    public DbSet<DbSessionInfo> Sessions { get; protected set; } = null!;

    #endregion

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema(_defaultSchema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DatabaseModule).Assembly);
        modelBuilder.Entity<DbMemeUserSettings>().HasKey(x => x.MemeUserId);
        modelBuilder.Entity<DbMemeUserSettings>().Property(x => x.MemeUserId).ValueGeneratedNever();
    }
}
