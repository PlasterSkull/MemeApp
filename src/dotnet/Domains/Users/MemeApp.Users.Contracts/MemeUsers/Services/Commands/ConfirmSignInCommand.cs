using System.Reactive;
using ActualLab.CommandR.Commands;
using MessagePack;

namespace MemeApp.Users.Contracts;

[MessagePackObject]
public sealed partial record ConfirmSignInCommand(
    [property: Key(0)] Session Session,
    [property: Key(1)] ConfirmationCode Code)
    : ISessionCommand<Unit>
    , IBackendCommand
{
    public override string ToString() => nameof(ConfirmSignInCommand);
}
