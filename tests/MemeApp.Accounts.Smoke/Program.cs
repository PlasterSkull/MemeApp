using MemeApp.Accounts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

static void Check(bool value, string message)
{
    if (!value)
        throw new Exception(message);
}

await using var database = new SqliteConnection("Data Source=:memory:");
await database.OpenAsync();
var services = new ServiceCollection();
services.AddLogging();
services.AddDataProtection();
services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
services.AddDbContext<AccountsDbContext>(options => options.UseSqlite(database));
services.AddMemeAccounts();
services.AddSingleton<TestMailbox>();
services.AddSingleton<IAccountMailSender>(sp => sp.GetRequiredService<TestMailbox>());
await using var provider = services.BuildServiceProvider();
await using var scope = provider.CreateAsyncScope();
await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database.EnsureCreatedAsync();
var accounts = scope.ServiceProvider.GetRequiredService<AccountService>();
var mailbox = scope.ServiceProvider.GetRequiredService<TestMailbox>();
const string oldPassword = "OldPass123!x";
const string newPassword = "NewPass123!x";
Check((await accounts.Register("alice", "alice@example.test", oldPassword)).Succeeded, "Registration failed");
Check(await accounts.CheckPassword("alice", oldPassword) is null, "Unconfirmed account logged in");
Check(!await accounts.Confirm(mailbox.UserId!, "invalid"), "Bad confirmation accepted");
await accounts.ResendConfirmation("alice@example.test");
Check(await accounts.Confirm(mailbox.UserId!, mailbox.Token!), "Confirmation failed");
Check(await accounts.CheckPassword("ALICE", oldPassword) is not null, "Username login failed");
Check(await accounts.CheckPassword("ALICE@EXAMPLE.TEST", oldPassword) is not null, "Email login failed");
Check(await accounts.CheckPassword("alice", "wrong") is null, "Wrong password accepted");
Check(!(await accounts.Register("bob", "ALICE@example.test", oldPassword)).Succeeded, "Duplicate email accepted");
await accounts.RequestPasswordReset("missing@example.test");
await accounts.RequestPasswordReset("alice@example.test");
var reset = mailbox.Token!;
Check(await accounts.ResetPassword(mailbox.UserId!, reset, newPassword), "Password reset failed");
Check(!await accounts.ResetPassword(mailbox.UserId!, reset, oldPassword), "Reset token replay accepted");
Check(await accounts.CheckPassword("alice", oldPassword) is null, "Old password accepted");
Check(await accounts.CheckPassword("alice", newPassword) is not null, "New password rejected");
Check((await accounts.Register("locked", "locked@example.test", oldPassword)).Succeeded, "Second registration failed");
Check(await accounts.Confirm(mailbox.UserId!, mailbox.Token!), "Second confirmation failed");
for (var i = 0; i < 5; i++)
    Check(await accounts.CheckPassword("locked", "incorrect") is null, "Incorrect password accepted");
Check(await accounts.CheckPassword("locked", oldPassword) is null, "Lockout bypassed");
Console.WriteLine("PASS: registration, confirmation, username/email login, reset and replay");

sealed class TestMailbox : IAccountMailSender
{
    public string? UserId { get; private set; }
    public string? Token { get; private set; }
    public Task SendConfirmation(string address, string userId, string token, CancellationToken cancellationToken)
    {
        UserId = userId;
        Token = token;
        return Task.CompletedTask;
    }

    public Task SendPasswordReset(string address, string userId, string token, CancellationToken cancellationToken)
        => SendConfirmation(address, userId, token, cancellationToken);
}
