using MemeApp.Common.HostModule;
using MemeApp.Infrastructure.MediaStorage;

namespace MemeApp.Apps.ServerHost;

[DependsOn<ServerInfrastructureModule>]
[DependsOn<MediaStorageModule>]
internal sealed class ServerStorageInfrastructureModule : ConfigurationModule
{
}
