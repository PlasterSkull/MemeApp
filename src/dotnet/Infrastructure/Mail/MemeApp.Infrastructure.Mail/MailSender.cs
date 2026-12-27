using MemeApp.Infrastructure.Mail.Contracts;
using MemeApp.Users.Contracts;

namespace MemeApp.Infrastructure.Mail;

internal sealed class MailSender : IMailSender
{
    public Task SendCodeAsync(Email recipient, ConfirmationCode code, Guid challengeId, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task MarkCodeReadyAsync(Guid challengeId, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
