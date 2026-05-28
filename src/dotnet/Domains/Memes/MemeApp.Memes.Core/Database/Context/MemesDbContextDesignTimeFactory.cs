using MemeApp.Common;
using Microsoft.EntityFrameworkCore.Design;

namespace MemeApp.Memes.Core;

internal sealed class MemesDbContextDesignTimeFactory : IDesignTimeDbContextFactory<MemesDbContext>
{
    public MemesDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<MemesDbContext>()
            .UseNpgsql(AppConstants.Database.LocalDevDatabase);

        return new MemesDbContext(builder.Options);
    }
}
