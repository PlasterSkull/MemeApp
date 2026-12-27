using MemeApp.Infrastructure.Mail.Contracts;
using MemeApp.Users.Contracts;

namespace MemeApp.Apps.ServerHost.LocalAccount;

internal sealed class LocalMailbox : IMailSender
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, (string Code, Guid ChallengeId, bool Ready)> _codes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<Guid> _retired = [];
    private readonly Dictionary<Guid, Guid> _inFlight = [];

    public event Action? Changed;

    public Task SendCodeAsync(Email recipient, ConfirmationCode code, Guid challengeId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSyntheticAddress(recipient.Value))
        {
            throw new InvalidOperationException("Only synthetic email addresses are supported.");
        }

        lock (_sync)
        {
            _codes[recipient.Value] = (code.Value, challengeId, false);
        }

        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public Task MarkCodeReadyAsync(Guid challengeId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            foreach (var address in _codes.Keys.ToArray())
            {
                var message = _codes[address];
                if (message.ChallengeId == challengeId)
                {
                    _codes[address] = (message.Code, challengeId, true);
                }
            }
        }

        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public bool TryGetCode(string address, Guid challengeId, DateTime expiresAt, out string? code)
    {
        code = null;
        if (!IsSyntheticAddress(address))
        {
            return false;
        }

        lock (_sync)
        {
            if (expiresAt <= DateTime.UtcNow || _retired.Contains(challengeId) || _inFlight.ContainsKey(challengeId) ||
                !_codes.TryGetValue(address, out var message) || message.ChallengeId != challengeId || !message.Ready)
            {
                return false;
            }

            code = message.Code;
            return true;
        }
    }

    public void Suppress(Guid challengeId)
    {
        lock (_sync)
        {
            _retired.Add(challengeId);
        }

        Changed?.Invoke();
    }

    public bool TrySuppress(string address, Guid challengeId, DateTime expiresAt, out Guid lease)
    {
        lease = Guid.Empty;
        lock (_sync)
        {
            if (expiresAt <= DateTime.UtcNow || _retired.Contains(challengeId) || _inFlight.ContainsKey(challengeId) ||
                !_codes.TryGetValue(address, out var message) || message.ChallengeId != challengeId || !message.Ready)
            {
                return false;
            }

            lease = Guid.NewGuid();
            _inFlight.Add(challengeId, lease);
        }

        Changed?.Invoke();
        return true;
    }

    public void Allow(Guid challengeId, Guid lease)
    {
        lock (_sync)
        {
            if (_inFlight.TryGetValue(challengeId, out var currentLease) && currentLease == lease)
            {
                _inFlight.Remove(challengeId);
            }
        }

        Changed?.Invoke();
    }

    public static bool IsSyntheticAddress(string address) =>
        Email.Validate(address) && address.EndsWith("@example.invalid", StringComparison.OrdinalIgnoreCase);
}
