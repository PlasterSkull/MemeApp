namespace MemeApp.Accounts;

// Tokens are credentials: implementations must not log them or expose the mailbox publicly.
public interface IAccountMailSender
{
    Task SendConfirmation(string address, string userId, string token, CancellationToken cancellationToken);
    Task SendPasswordReset(string address, string userId, string token, CancellationToken cancellationToken);
}
