using MemeApp.Common.HostModule;
using MemeApp.Memes.Core;
using MemeApp.Users.Core;

namespace MemeApp.Apps.ServerHost;

[DependsOn<ServiceDefaultsModule>]
[DependsOn<UsersModule>]
[DependsOn<MemesModule>]
public class ServerRootModule : ConfigurationModule
{
}
