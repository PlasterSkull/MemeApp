using ActualLab.Fusion;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace MemeApp.Apps.ServerHost.LocalAccount;

internal sealed class LocalSessionCircuitHandler(
    IHttpContextAccessor httpContextAccessor,
    ISessionResolver circuitSession) : CircuitHandler
{
    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var requestSession = httpContextAccessor.HttpContext?.RequestServices.GetService<ISessionResolver>();
        if (requestSession?.HasSession != true)
        {
            return;
        }

        var session = await requestSession
            .GetSession(cancellationToken)
            .ConfigureAwait(false);
        if (!circuitSession.HasSession)
        {
            circuitSession.Session = session;
        }
    }
}
