using MemeApp.Common.HostModule;
using MemeApp.Infrastructure.Mail.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace MemeApp.Infrastructure.Mail;

public sealed class MailModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context) =>
        context.Services.AddSingleton<IMailSender, MailSender>();
}
