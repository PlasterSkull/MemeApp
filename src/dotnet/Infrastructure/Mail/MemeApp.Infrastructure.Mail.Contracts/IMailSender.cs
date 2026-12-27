using MemeApp.Users.Contracts;

namespace MemeApp.Infrastructure.Mail.Contracts;

// Server-only contract. Implementations must not log the supplied values.
public interface IMailSender
{
    Task SendCodeAsync(Email recipient, ConfirmationCode code, Guid challengeId, CancellationToken cancellationToken);
    Task MarkCodeReadyAsync(Guid challengeId, CancellationToken cancellationToken);
}
