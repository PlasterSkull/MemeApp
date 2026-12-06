using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace MemeApp.Accounts;

// Server-side identity operations. This is not a session or authorization implementation.
public sealed class AccountService(UserManager<IdentityUser> users, IAccountMailSender mail)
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
        await mail.SendConfirmation(email, user.Id, token, cancellationToken);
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
        await mail.SendConfirmation(email, user.Id, token, cancellationToken);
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
        await mail.SendPasswordReset(email, user.Id, token, cancellationToken);
    }

    public async Task<bool> ResetPassword(string userId, string token, string password)
    {
        var user = await users.FindByIdAsync(userId);
        return user is not null && await users.IsEmailConfirmedAsync(user)
            && (await users.ResetPasswordAsync(user, token, password)).Succeeded;
    }
}
