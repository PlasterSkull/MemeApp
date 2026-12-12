namespace MemeApp.Users.Contracts;

public interface IMemeUserBackendService
    : IComputeService
    , IBackendService
{
    [ComputeMethod]
    Task<MemeUser?> GetAsync(MemeUserId id, CancellationToken cancellationToken);

    // Advisory database reads, not reservations or cached Fusion computations.
    Task<bool> IsLoginAvailableAsync(Login login, CancellationToken cancellationToken);
    Task<bool> IsEmailAvailableAsync(Email email, CancellationToken cancellationToken);

    [CommandHandler]
    Task<SignUpResult> SignUpAsync(SignUpCommand command, CancellationToken cancellationToken);

    [CommandHandler]
    Task ConfirmSignUpAsync(ConfirmSignUpCommand command, CancellationToken cancellationToken);

    [CommandHandler]
    Task<SignInResult> SignInAsync(SignInCommand command, CancellationToken cancellationToken);

    [CommandHandler]
    Task ConfirmSignInAsync(ConfirmSignInCommand command, CancellationToken cancellationToken);
}
