namespace MemeApp.Apps.UI.Core.Account;

internal enum AccountInteractionOutcome
{
    Unknown = 0,
    AwaitingCode = 1,
    Rejected = 2,
    RetryLater = 3,
    Confirmed = 4,
}
