namespace MemeApp.Users.Core;

public interface IConfirmationCodeGenerator
{
    ConfirmationCode Generate();
}
