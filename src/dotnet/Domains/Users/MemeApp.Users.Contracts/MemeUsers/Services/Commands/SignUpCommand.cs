using ActualLab.CommandR.Commands;

namespace MemeApp.Users.Contracts;

public sealed record SignUpCommand(
    Session Session,
    Login Login,
    Email Email,
    Password Password)
    : ISessionCommand<SignUpResult>
    , IBackendCommand
{
    public override string ToString() => nameof(SignUpCommand);
}
