using MemeApp.Infrastructure.Mail.Contracts;
using MemeApp.Users.Contracts;

namespace MemeApp.Apps.ServerHost.LocalAccount;

internal sealed class LocalMailbox : IMailSender
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, (string Code, long Revision)> _codes = new(StringComparer.OrdinalIgnoreCase);
    private long _revision;

    public event Action? Changed;

    public long Revision
    {
        get
        {
            lock (_sync)
            {
                return _revision;
            }
        }
    }

    public Task SendCodeAsync(Email recipient, ConfirmationCode code, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSyntheticAddress(recipient.Value))
        {
            throw new InvalidOperationException("Only synthetic email addresses are supported.");
        }

        lock (_sync)
        {
            _codes[recipient.Value] = (code.Value, ++_revision);
        }

        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public bool TryGetCodeAfter(string address, long minimumRevision, out string? code)
    {
        code = null;
        if (!IsSyntheticAddress(address))
        {
            return false;
        }

        lock (_sync)
        {
            if (!_codes.TryGetValue(address, out var message) || message.Revision <= minimumRevision)
            {
                return false;
            }

            code = message.Code;
            return true;
        }
    }

    public static bool IsSyntheticAddress(string address) =>
        Email.Validate(address) && address.EndsWith("@example.invalid", StringComparison.OrdinalIgnoreCase);
}
