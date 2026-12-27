using ActualLab.Fusion.Authentication.Services;
using ActualLab.Fusion.EntityFramework.Operations;

namespace MemeApp.Users.Core;

internal class UsersDbContext(DbContextOptions<UsersDbContext> _options)
    : DbContextBase(_options)
{
    #region Fields

    private const string DefaultSchema = "users_schema";
    internal const string UniqueEmailIndex = "IX_Users_NormalizedEmail";
    internal const string UniqueLoginIndex = "IX_Users_NormalizedLogin";
    internal const string ChallengeSessionKey = "PK_ConfirmationChallenges";

    #endregion

    #region Entities

    public DbSet<DbMemeUser> Users { get; protected set; } = null!;
    public DbSet<DbMemeUserSettings> UserSettings { get; protected set; } = null!;
    public DbSet<DbUserIdentity<long>> UserIdentities { get; protected set; } = null!;
    public DbSet<DbSessionInfo> Sessions { get; protected set; } = null!;
    public DbSet<DbMemeUserConfirmationChallenge> ConfirmationChallenges { get; protected set; } = null!;
    public DbSet<DbLocalSessionGeneration> LocalSessionGenerations { get; protected set; } = null!;
    public DbSet<DbEvent> Events { get; protected set; } = null!;
    public DbSet<DbOperation> Operations { get; protected set; } = null!;

    #endregion

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema(DefaultSchema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DatabaseModule).Assembly);
        modelBuilder
            .Entity<DbMemeUserSettings>()
            .HasKey(settings => settings.MemeUserId);
        modelBuilder
            .Entity<DbMemeUserSettings>()
            .Property(settings => settings.MemeUserId)
            .ValueGeneratedNever();
        modelBuilder.Entity<DbMemeUser>(entity =>
        {
            entity
                .HasMany(user => user.Identities)
                .WithOne()
                .HasForeignKey(identity => identity.DbUserId);
            entity
                .Property(user => user.Email)
                .HasMaxLength(320)
                .IsRequired();
            entity
                .Property(user => user.NormalizedEmail)
                .HasMaxLength(320)
                .IsRequired();
            entity
                .Property(user => user.NormalizedLogin)
                .HasMaxLength(256)
                .IsRequired();
            entity
                .Property(user => user.PasswordHash)
                .IsRequired();
            entity
                .HasIndex(user => user.NormalizedEmail)
                .IsUnique()
                .HasDatabaseName(UniqueEmailIndex);
            entity
                .HasIndex(user => user.NormalizedLogin)
                .IsUnique()
                .HasDatabaseName(UniqueLoginIndex);
        });
        modelBuilder.Entity<DbMemeUserConfirmationChallenge>(entity =>
        {
            entity
                .HasKey(challenge => new { challenge.SessionDigest, challenge.Purpose })
                .HasName(ChallengeSessionKey);
            entity
                .Property(challenge => challenge.SessionDigest)
                .HasMaxLength(64);
            entity
                .Property(challenge => challenge.ChallengeId)
                .IsConcurrencyToken();
            entity
                .HasIndex(challenge => new { challenge.UserId, challenge.Purpose })
                .IsUnique();
            entity
                .HasOne<DbMemeUser>()
                .WithMany()
                .HasForeignKey(challenge => challenge.UserId);
        });
        modelBuilder.Entity<DbLocalSessionGeneration>(entity =>
        {
            entity.HasKey(generation => generation.SessionDigest);
            entity.Property(generation => generation.SessionDigest).HasMaxLength(64);
        });
    }
}
