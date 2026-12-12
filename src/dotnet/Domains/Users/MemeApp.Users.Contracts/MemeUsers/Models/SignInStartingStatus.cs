namespace MemeApp.Users.Contracts;

public enum SignInStartingStatus : int
{
    InvalidCredentials = 0,
    AwaitingSignInConfirmation = 1,
    AwaitingSignUpConfirmation = 2,
    TryAgainLater = 3,
}
