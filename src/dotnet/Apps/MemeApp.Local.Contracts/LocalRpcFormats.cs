using ActualLab.Rpc;
using Microsoft.Extensions.DependencyInjection;

namespace MemeApp.Local.Contracts;

public static class LocalRpcFormats
{
    // Restrict exposed formats; JSON without polymorphic argument serialization.
    // Both clients and servers must retain the same restricted wire format.
    public static IServiceCollection AddLocalRpcFormats(this IServiceCollection services)
    {
        services.AddRpc().ConfigureWireFormats(formats => {
            formats.Clear();
            formats.Add(RpcDefaultWireFormats.SystemJsonV5NP);
            formats.DefaultFormat = RpcDefaultWireFormats.SystemJsonV5NP;
        });
        return services;
    }
}
