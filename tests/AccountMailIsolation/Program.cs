using MemeApp.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

var users = new FakeUsers();
var mail = new FakeMail();
var logs = new CaptureLogger();
var service = new AccountService(users, mail, logs);

foreach (var confirmed in new[] { false, true })
{
    users.User = new IdentityUser { Id = "user-secret", Email = "person@example.com", EmailConfirmed = confirmed };
    mail.Calls = 0;
    await service.ResendConfirmation(users.User.Email);
    await service.RequestPasswordReset(users.User.Email);
    Check(mail.Calls == 1, "Only the eligible flow sends mail, even when sending fails.");
}
users.User = null;
mail.Calls = 0;
await service.ResendConfirmation("missing@example.com");
await service.RequestPasswordReset("missing@example.com");
Check(mail.Calls == 0, "Missing accounts do not send mail.");

try
{
    await service.Register("name", "person@example.com", "Password1!");
    throw new Exception("Registration must report mail failure.");
}
catch (InvalidOperationException e)
{
    Check(!e.ToString().Contains("provider-secret") && e.InnerException is null, "Registration failure is sanitized.");
}
Check(!string.Join(" ", logs.Messages).Contains("provider-secret")
    && !string.Join(" ", logs.Messages).Contains("person@example.com")
    && !string.Join(" ", logs.Messages).Contains("token-secret"), "Logs contain no provider details or credentials.");

using var cancelled = new CancellationTokenSource();
cancelled.Cancel();
users.User = new IdentityUser { Id = "user-secret", EmailConfirmed = false };
mail.Cancel = true;
try
{
    await service.ResendConfirmation("person@example.com", cancelled.Token);
    throw new Exception("Caller cancellation must propagate.");
}
catch (OperationCanceledException) { }
Console.WriteLine("Account mail isolation checks passed.");

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

sealed class FakeMail : IAccountMailSender
{
    public int Calls;
    public bool Cancel;
    public Task SendConfirmation(string address, string userId, string token, CancellationToken cancellationToken) => Fail(cancellationToken);
    public Task SendPasswordReset(string address, string userId, string token, CancellationToken cancellationToken) => Fail(cancellationToken);
    private Task Fail(CancellationToken cancellationToken)
    {
        Calls++;
        if (Cancel) throw new OperationCanceledException(cancellationToken);
        throw new Exception("provider-secret person@example.com token-secret");
    }
}

sealed class FakeUsers : UserManager<IdentityUser>
{
    public IdentityUser? User;
    public FakeUsers() : base(new StubStore(), Microsoft.Extensions.Options.Options.Create(new IdentityOptions()), new PasswordHasher<IdentityUser>(),
        Array.Empty<IUserValidator<IdentityUser>>(), Array.Empty<IPasswordValidator<IdentityUser>>(),
        new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(), null!, null!) { }
    public override Task<IdentityUser?> FindByEmailAsync(string email) => Task.FromResult(User);
    public override Task<bool> IsEmailConfirmedAsync(IdentityUser user) => Task.FromResult(user.EmailConfirmed);
    public override Task<string> GenerateEmailConfirmationTokenAsync(IdentityUser user) => Task.FromResult("token-secret");
    public override Task<string> GeneratePasswordResetTokenAsync(IdentityUser user) => Task.FromResult("token-secret");
    public override Task<IdentityResult> CreateAsync(IdentityUser user, string password) => Task.FromResult(IdentityResult.Success);
}

sealed class StubStore : IUserStore<IdentityUser>
{
    public void Dispose() { }
    public Task<IdentityResult> CreateAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<IdentityResult> DeleteAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<IdentityUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<IdentityUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<string?> GetNormalizedUserNameAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<string> GetUserIdAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<string?> GetUserNameAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task SetNormalizedUserNameAsync(IdentityUser user, string? normalizedName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task SetUserNameAsync(IdentityUser user, string? userName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<IdentityResult> UpdateAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotImplementedException();
}

sealed class CaptureLogger : ILogger<AccountService>
{
    public List<string> Messages { get; } = [];
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => Messages.Add(formatter(state, exception) + exception);
}
