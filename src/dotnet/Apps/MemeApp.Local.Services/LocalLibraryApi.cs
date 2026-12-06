using System.Text.Json;
using MemeApp.Accounts;
using MemeApp.Library.Server;
using MemeApp.Local.Contracts;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace MemeApp.Local.Services;

// Test-only adapter; deliberately no Fusion computed caching around authorization.
public class LocalLibraryApi(IServiceScopeFactory scopes, LocalSessions sessions, LibraryStore library) : ILocalLibraryApi
{
    public async Task<bool> Register(string username, string email, string password, CancellationToken cancellationToken = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<AccountService>().Register(username, email, password, cancellationToken)).Succeeded;
    }

    public async Task<bool> Confirm(string userId, string code, CancellationToken cancellationToken = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AccountService>().Confirm(userId, code);
    }

    public async Task<string?> Login(string login, string password, CancellationToken cancellationToken = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<AccountService>().CheckPassword(login, password);
        return user is null ? null : await sessions.Issue(scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>(), user);
    }

    public async Task RequestPasswordReset(string email, CancellationToken cancellationToken = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AccountService>().RequestPasswordReset(email, cancellationToken);
    }

    public async Task<bool> ResetPassword(string userId, string code, string password, CancellationToken cancellationToken = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AccountService>().ResetPassword(userId, code, password);
    }

    public Task Logout(string token, CancellationToken cancellationToken = default)
    {
        sessions.Revoke(token);
        return Task.CompletedTask;
    }

    public async Task Create(string token, Guid operationId, Guid itemId, string[] tags, CancellationToken cancellationToken = default)
    {
        var owner = await Owner(token);
        cancellationToken.ThrowIfCancellationRequested();
        lock (library)
            library.Create(owner, operationId, itemId, tags);
    }

    public async Task<string?> Read(string token, Guid itemId, CancellationToken cancellationToken = default)
    {
        var owner = await Owner(token);
        cancellationToken.ThrowIfCancellationRequested();
        lock (library)
        {
            var value = library.Read(owner, itemId);
            return value is null ? null : JsonSerializer.Serialize(new { value.Value.Revision, value.Value.Tags });
        }
    }

    public async Task<string> UpdateTags(string token, Guid operationId, Guid itemId, long baseRevision, string[] tags, CancellationToken cancellationToken = default)
    {
        var owner = await Owner(token);
        cancellationToken.ThrowIfCancellationRequested();
        lock (library)
            return JsonSerializer.Serialize(library.UpdateTags(owner, operationId, itemId, baseRevision, tags));
    }

    private async Task<string> Owner(string token)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await sessions.Require(scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>(), token);
    }
}
