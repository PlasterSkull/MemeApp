using MemeApp.Users.Contracts;

namespace MemeApp.Apps.ServerHost.LocalAccount;

internal static class LocalSyntheticEmail
{
    public static bool IsAllowed(string address) =>
        Email.Validate(address) && address.EndsWith("@example.invalid", StringComparison.OrdinalIgnoreCase);
}
