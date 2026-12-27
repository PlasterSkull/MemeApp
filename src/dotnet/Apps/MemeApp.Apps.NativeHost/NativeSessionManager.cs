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

            var saved = await ReadStoredAsync(cancellationToken)
                .ConfigureAwait(false);
            Session session;
            if (saved is null)
            {
                session = await sessions
                    .CreateAsync(cancellationToken)
                    .WaitAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                Session storedSession;
                try
                {
                    storedSession = new Session(saved).RequireValid();
                }
                catch (Exception exception)
                {
                    throw new NativeSessionStorageException(exception);
                }

                session = await sessions
                    .ValidateAsync(storedSession, cancellationToken)
                    .WaitAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!string.Equals(saved, session.Id, StringComparison.Ordinal))
            {
                await WriteStoredAsync(session.Id, cancellationToken)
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

    private static async Task<string?> ReadStoredAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await SecureStorage.Default
                .GetAsync(StorageKey)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new NativeSessionStorageException(exception);
        }
    }

    private static async Task WriteStoredAsync(string sessionId, CancellationToken cancellationToken)
    {
        try
        {
            await SecureStorage.Default
                .SetAsync(StorageKey, sessionId)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new NativeSessionStorageException(exception);
        }
    }
}

public sealed class NativeSessionStorageException(Exception innerException)
    : Exception("The local native session could not be read or stored.", innerException);
