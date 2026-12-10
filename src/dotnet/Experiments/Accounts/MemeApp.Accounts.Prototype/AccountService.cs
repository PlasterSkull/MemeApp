using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace MemeApp.Accounts;

// Server-side identity operations. This is not a session or authorization implementation.
public sealed class AccountService(UserManager<IdentityUser> users, IAccountMailSender mail, ILogger<AccountService>? logger = null)
{
    public async Task<IdentityResult> Register(string username, string email, string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Contains('@') || username != username.Trim()
            || string.IsNullOrWhiteSpace(email) || email != email.Trim() || !new EmailAddressAttribute().IsValid(email))
            return IdentityResult.Failed(new IdentityError { Code = "InvalidAccount", Description = "Invalid account details." });
        var user = new IdentityUser { UserName = username, Email = email };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
            return result;
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        try
        {
            await mail.SendConfirmation(email, user.Id, token, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            logger?.LogWarning("Registration confirmation mail failed.");
            // The account may already exist; do not expose provider details or imply rollback.
            throw new InvalidOperationException("Registration confirmation mail could not be sent.");
        }
        return IdentityResult.Success;
    }

    public async Task<bool> Confirm(string userId, string token)
    {
        var user = await users.FindByIdAsync(userId);
        return user is not null && (await users.ConfirmEmailAsync(user, token)).Succeeded;
    }

    public async Task ResendConfirmation(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
            return;
        var user = await users.FindByEmailAsync(email);
        if (user is null || await users.IsEmailConfirmedAsync(user))
            return;
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        try
        {
            await mail.SendConfirmation(email, user.Id, token, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Do not log the exception, address or token: providers can include them in errors.
            logger?.LogWarning("Account confirmation mail attempt failed.");
        }
    }

    // Login failures intentionally expose no account, confirmation or password information.
    // A real host must also enforce a rate limit and issue revocable authenticated sessions.
    public async Task<IdentityUser?> CheckPassword(string login, string password)
    {
        if (string.IsNullOrWhiteSpace(login) || string.IsNullOrEmpty(password))
            return null;
        var user = login.Contains('@') ? await users.FindByEmailAsync(login) : await users.FindByNameAsync(login);
        if (user is null || !await users.IsEmailConfirmedAsync(user) || await users.IsLockedOutAsync(user))
            return null;
        if (!await users.CheckPasswordAsync(user, password))
        {
            await users.AccessFailedAsync(user);
            return null;
        }
        await users.ResetAccessFailedCountAsync(user);
        return user;
    }

    public async Task RequestPasswordReset(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
            return;
        var user = await users.FindByEmailAsync(email);
        if (user is null || !await users.IsEmailConfirmedAsync(user))
            return;
        var token = await users.GeneratePasswordResetTokenAsync(user);
        try
        {
            await mail.SendPasswordReset(email, user.Id, token, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            logger?.LogWarning("Account password reset mail attempt failed.");
        }
    }

    public async Task<bool> ResetPassword(string userId, string token, string password)
    {
        var user = await users.FindByIdAsync(userId);
        return user is not null && await users.IsEmailConfirmedAsync(user)
            && (await users.ResetPasswordAsync(user, token, password)).Succeeded;
    }
}
