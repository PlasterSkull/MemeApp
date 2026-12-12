namespace MemeApp.Users.Contracts;

public enum SignUpStartingStatus : int
{
    AwaitingConfirmation = 0,
    LoginOrEmailUnavailable = 1,
    TryAgainLater = 2,
}
