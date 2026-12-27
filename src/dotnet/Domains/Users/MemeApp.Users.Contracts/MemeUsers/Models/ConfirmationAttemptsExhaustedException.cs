namespace MemeApp.Users.Contracts;

public sealed class ConfirmationAttemptsExhaustedException()
    : InvalidOperationException("Invalid or expired confirmation code.");
