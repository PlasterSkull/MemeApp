using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace MemeApp.Accounts;

public static class AccountRegistration
{
    // The host must separately configure AccountsDbContext, Data Protection and IAccountMailSender.
    public static IServiceCollection AddMemeAccounts(this IServiceCollection services)
    {
        services.AddIdentityCore<IdentityUser>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.SignIn.RequireConfirmedEmail = true;
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            options.Password.RequiredLength = 12;
        }).AddEntityFrameworkStores<AccountsDbContext>().AddDefaultTokenProviders();
        services.AddScoped<AccountService>();
        return services;
    }
}
