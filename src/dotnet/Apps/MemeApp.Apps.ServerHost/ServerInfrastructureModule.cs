using MemeApp.Apps.UI.Core.App;
using MemeApp.Common.HostModule;
using MemeApp.Infrastructure.Caching.Redis;
using MemeApp.Infrastructure.Mail;

namespace MemeApp.Apps.ServerHost;

[DependsOn<MailModule>]
[DependsOn<RedisCacheModule>]
[DependsOn<AppModule>]
internal sealed class ServerInfrastructureModule : ConfigurationModule
{
}
