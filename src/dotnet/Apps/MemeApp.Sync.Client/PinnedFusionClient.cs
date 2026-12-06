using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ActualLab.Fusion;
using ActualLab.Rpc;
using ActualLab.Rpc.Clients;
using ActualLab.Rpc.WebSockets;
using MemeApp.Local.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace MemeApp.Sync.Client;

// Experimental explicit certificate pinning. Never learn the pin from the connection being protected.
public static class PinnedFusionClient
{
    public static ServiceProvider Create(Uri endpoint, byte[] certificateSha256)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(certificateSha256);
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps || certificateSha256.Length != 32)
            throw new ArgumentException("An HTTPS endpoint and a SHA-256 certificate pin are required.");
        var pin = certificateSha256.ToArray();
        var services = new ServiceCollection();
        services.AddLogging();
        var fusion = services.AddFusion();
        fusion.Rpc.AddWebSocketClient(_ => RpcWebSocketClientOptions.Default with
        {
            HostUrlResolver = _ => endpoint.ToString(),
            WebSocketOwnerFactory = peer =>
            {
                var socket = new ClientWebSocket();
                socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
                {
                    if (certificate is null || (errors & (SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateNotAvailable)) != 0)
                        return false;
                    using var parsed = new X509Certificate2(certificate);
                    var now = DateTime.UtcNow;
                    if (now < parsed.NotBefore.ToUniversalTime() || now > parsed.NotAfter.ToUniversalTime())
                        return false;
                    return CryptographicOperations.FixedTimeEquals(SHA256.HashData(parsed.RawData), pin);
                };
                return new WebSocketOwner(peer.Ref.ToString(), socket, peer.Hub.Services);
            },
        });
        fusion.AddClient<ILocalLibraryApi>();
        services.AddLocalRpcFormats();
        return services.BuildServiceProvider();
    }
}
