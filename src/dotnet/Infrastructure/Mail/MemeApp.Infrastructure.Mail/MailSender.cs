using MemeApp.Infrastructure.Mail.Contracts;
using MemeApp.Users.Contracts;

namespace MemeApp.Infrastructure.Mail;

internal sealed class MailSender : IMailSender
{
    public Task SendCodeAsync(Email recipient, ConfirmationCode code, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
