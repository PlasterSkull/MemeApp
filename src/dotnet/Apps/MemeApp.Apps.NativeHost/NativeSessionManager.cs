using ActualLab.Fusion;
using MemeApp.Users.Contracts;

namespace MemeApp.Apps.NativeHost;

// Only registered when the developer explicitly supplies a loopback endpoint.
public sealed class NativeSessionManager(INativeSessionService sessions)
{
    private const string StorageKey = "MemeApp.LocalDevelopment.FusionSession";
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Session? _session;

    public async Task<Session> AcquireAsync(CancellationToken cancellationToken)
    {
        await _lock
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);
        try
        {
            if (_session is not null)
            {
                return _session;
            }

            var saved = await SecureStorage.Default
                .GetAsync(StorageKey)
                .ConfigureAwait(false);
            var session = string.IsNullOrEmpty(saved)
                ? await sessions.CreateAsync(cancellationToken).ConfigureAwait(false)
                : await sessions.ValidateAsync(new Session(saved).RequireValid(), cancellationToken).ConfigureAwait(false);
            if (!string.Equals(saved, session.Id, StringComparison.Ordinal))
            {
                await SecureStorage.Default
                    .SetAsync(StorageKey, session.Id)
                    .ConfigureAwait(false);
            }

            _session = session;
            return session;
        }
        finally
        {
            _lock.Release();
        }
    }
}
