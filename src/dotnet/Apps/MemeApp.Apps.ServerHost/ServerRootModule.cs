using MemeApp.Common.HostModule;
using MemeApp.Infrastructure.MediaStorage;
using MemeApp.Memes.Core;
using MemeApp.Users.Core;

namespace MemeApp.Apps.ServerHost;

[DependsOn<ServiceDefaultsModule>]
[DependsOn<MediaStorageModule>]
[DependsOn<UsersModule>]
[DependsOn<MemesModule>]
public class ServerRootModule : ConfigurationModule
{
}
