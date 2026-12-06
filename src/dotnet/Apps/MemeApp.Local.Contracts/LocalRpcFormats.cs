using ActualLab.Rpc;
using Microsoft.Extensions.DependencyInjection;

namespace MemeApp.Local.Contracts;

public static class LocalRpcFormats
{
    // Restrict exposed formats; JSON without polymorphic argument serialization.
    // Register after AddFusion/AddWebSocketClient so this instance wins in DI.
    public static IServiceCollection AddLocalRpcFormats(this IServiceCollection services)
    {
        services.AddSingleton(new RpcSerializationFormatResolver(
            RpcSerializationFormat.SystemJsonV5NP.Key, [RpcSerializationFormat.SystemJsonV5NP]));
        return services;
    }
}
