namespace MemeApp.Apps.ServerHost.LocalAccount;

// Volatile UI coordination only; this is not durable recovery fencing.
internal sealed class LocalConfirmationTracker
{
    private readonly Lock _sync = new();
    private readonly HashSet<Guid> _retired = [];
    private readonly Dictionary<Guid, Guid> _inFlight = [];

    public bool IsAvailable(Guid challengeId, DateTime expiresAt)
    {
        lock (_sync)
        {
            return expiresAt > DateTime.UtcNow &&
                !_retired.Contains(challengeId) &&
                !_inFlight.ContainsKey(challengeId);
        }
    }

    public void Retire(Guid challengeId)
    {
        lock (_sync)
        {
            _retired.Add(challengeId);
        }
    }

    public bool TryAcquire(Guid challengeId, DateTime expiresAt, out Guid lease)
    {
        lease = Guid.Empty;
        lock (_sync)
        {
            if (expiresAt <= DateTime.UtcNow || _retired.Contains(challengeId) || _inFlight.ContainsKey(challengeId))
            {
                return false;
            }

            lease = Guid.NewGuid();
            _inFlight.Add(challengeId, lease);
            return true;
        }
    }

    public void ReleaseRejected(Guid challengeId, Guid lease)
    {
        lock (_sync)
        {
            if (_inFlight.TryGetValue(challengeId, out var currentLease) && currentLease == lease)
            {
                _inFlight.Remove(challengeId);
            }
        }
    }
}
