using Microsoft.EntityFrameworkCore.Design;

namespace MemeApp.Users.Core.Database.Context;

internal sealed class UsersDbContextDesignTimeFactory : IDesignTimeDbContextFactory<UsersDbContext>
{
    private const string _connectionString =
        "Server=localhost;Database=memeapp_test;Port=5432;User Id=postgres;Password=postgres;Include Error Detail=True";

    public UsersDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<UsersDbContext>()
            .UseNpgsql(_connectionString);

        return new UsersDbContext(builder.Options);
    }
}
