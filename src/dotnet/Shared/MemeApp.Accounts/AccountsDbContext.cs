using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace MemeApp.Accounts;

public sealed class AccountsDbContext(DbContextOptions<AccountsDbContext> options) : IdentityDbContext<IdentityUser>(options)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        // Identity's application-level uniqueness check alone races with concurrent registrations.
        builder.Entity<IdentityUser>().HasIndex(x => x.NormalizedEmail).IsUnique();
    }
}
