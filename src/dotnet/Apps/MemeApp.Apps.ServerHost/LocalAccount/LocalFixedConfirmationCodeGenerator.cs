using MemeApp.Users.Contracts;
using MemeApp.Users.Core;

namespace MemeApp.Apps.ServerHost.LocalAccount;

internal sealed class LocalFixedConfirmationCodeGenerator(string value) : IConfirmationCodeGenerator
{
    public ConfirmationCode Generate() => ConfirmationCode.New(value);
}
