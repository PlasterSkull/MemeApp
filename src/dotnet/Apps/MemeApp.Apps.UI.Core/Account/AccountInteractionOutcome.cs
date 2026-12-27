namespace MemeApp.Apps.UI.Core.Account;

public enum AccountInteractionOutcome
{
    Unknown = 0,
    AwaitingCode = 1,
    Rejected = 2,
    RetryLater = 3,
    Confirmed = 4,
    AttemptsExhausted = 5,
    AlreadySignedIn = 6,
}
