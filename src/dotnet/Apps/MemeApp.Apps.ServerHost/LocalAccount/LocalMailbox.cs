using System.Collections.Concurrent;
using MemeApp.Infrastructure.Mail.Contracts;
using MemeApp.Users.Contracts;

namespace MemeApp.Apps.ServerHost.LocalAccount;

internal sealed class LocalMailbox : IMailSender
{
    private readonly ConcurrentDictionary<string, string> _codes = new(StringComparer.OrdinalIgnoreCase);

    public Task SendCodeAsync(Email recipient, ConfirmationCode code, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSyntheticAddress(recipient.Value))
        {
            throw new InvalidOperationException("Only synthetic email addresses are supported.");
        }

        _codes[recipient.Value] = code.Value;
        return Task.CompletedTask;
    }

    public bool TryGetCode(string address, out string? code)
    {
        code = null;
        return IsSyntheticAddress(address) && _codes.TryGetValue(address, out code);
    }

    public static bool IsSyntheticAddress(string address) =>
        Email.Validate(address) && address.EndsWith("@example.invalid", StringComparison.OrdinalIgnoreCase);
}
