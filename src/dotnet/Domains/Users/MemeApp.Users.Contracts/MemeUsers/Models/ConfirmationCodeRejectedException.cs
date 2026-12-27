namespace MemeApp.Users.Contracts;

public sealed class ConfirmationCodeRejectedException()
    : InvalidOperationException("Invalid or expired confirmation code.");
