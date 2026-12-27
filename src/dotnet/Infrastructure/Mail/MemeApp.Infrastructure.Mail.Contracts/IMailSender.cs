using MemeApp.Users.Contracts;

namespace MemeApp.Infrastructure.Mail.Contracts;

// Server-only contract. Implementations must not log the supplied values.
public interface IMailSender
{
    Task SendCodeAsync(Email recipient, ConfirmationCode code, CancellationToken cancellationToken);
}
