namespace MemeApp.Accounts;

// Supply the API key from a secret store, never from committed configuration.
public sealed class ResendAccountMailOptions
{
    public string ApiKey { get; set; } = "";
    public string From { get; set; } = "";
    public string ConfirmationUrl { get; set; } = "";
    public string PasswordResetUrl { get; set; } = "";
}
