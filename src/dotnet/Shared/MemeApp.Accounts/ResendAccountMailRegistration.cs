using Microsoft.Extensions.DependencyInjection;

namespace MemeApp.Accounts;

public static class ResendAccountMailRegistration
{
    public static IServiceCollection AddResendAccountMail(this IServiceCollection services, Action<ResendAccountMailOptions> configure)
    {
        services.Configure(configure);
        // Do not allow redirects to forward credentials or message contents to another origin.
        services.AddHttpClient<IAccountMailSender, ResendAccountMailSender>()
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        return services;
    }
}
