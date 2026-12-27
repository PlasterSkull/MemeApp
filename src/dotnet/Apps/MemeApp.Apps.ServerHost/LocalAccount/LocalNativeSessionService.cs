using ActualLab.CommandR;
using ActualLab.Fusion;
using ActualLab.Fusion.Authentication;
using MemeApp.Users.Contracts;

namespace MemeApp.Apps.ServerHost.LocalAccount;

// Registered only by the explicitly enabled loopback development composition.
public class LocalNativeSessionService(ICommander commander, IAuth auth) : INativeSessionService
{
    public virtual async Task<Session> CreateAsync(CancellationToken cancellationToken)
    {
        var session = Session.New();
        await commander
            .Call(new AuthBackend_SetupSession(session), cancellationToken)
            .ConfigureAwait(false);
        return session;
    }

    public virtual async Task<Session> ValidateAsync(Session session, CancellationToken cancellationToken)
    {
        var info = await auth
            .GetSessionInfo(session.RequireValid(), cancellationToken)
            .ConfigureAwait(false);
        if (info is null || info.IsSignOutForced)
        {
            return await this
                .CreateAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return session;
    }
}
