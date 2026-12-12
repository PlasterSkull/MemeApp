using ActualLab.CommandR.Commands;

namespace MemeApp.Users.Contracts;

public sealed record SignInCommand(Session Session, string LoginOrEmail, Password Password)
    : ISessionCommand<SignInResult>
    , IBackendCommand
{
    public override string ToString() => nameof(SignInCommand);
}
