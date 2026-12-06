using System.Text.Json;
using MemeApp.Accounts;
using MemeApp.Library.Server;
using MemeApp.Local.Contracts;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace MemeApp.Local.Services;

// Test-only adapter; deliberately no Fusion computed caching around authorization.
public class LocalLibraryApi(IServiceScopeFactory scopes, LocalSessions sessions, LibraryStore library, ChunkedMediaStore media) : ILocalLibraryApi
{
    private readonly TestAuthRateLimiter _authRate = new();

    public async Task<bool> Register(string username, string email, string password, CancellationToken cancellationToken = default)
    {
        _authRate.Check("register", email);
        await using var scope = scopes.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<AccountService>().Register(username, email, password, cancellationToken)).Succeeded;
    }

    public async Task<bool> Confirm(string userId, string code, CancellationToken cancellationToken = default)
    {
        _authRate.Check("confirm", userId);
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AccountService>().Confirm(userId, code);
    }

    public async Task ResendConfirmation(string email, CancellationToken cancellationToken = default)
    {
        _authRate.Check("resend", email);
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AccountService>().ResendConfirmation(email, cancellationToken);
    }

    public async Task<string?> Login(string login, string password, CancellationToken cancellationToken = default)
    {
        _authRate.Check("login", login);
        await using var scope = scopes.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<AccountService>().CheckPassword(login, password);
        return user is null ? null : await sessions.Issue(scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>(), user);
    }

    public Task<string> WhoAmI(string token, CancellationToken cancellationToken = default) => Owner(token);

    public async Task RequestPasswordReset(string email, CancellationToken cancellationToken = default)
    {
        _authRate.Check("reset-request", email);
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AccountService>().RequestPasswordReset(email, cancellationToken);
    }

    public async Task<bool> ResetPassword(string userId, string code, string password, CancellationToken cancellationToken = default)
    {
        _authRate.Check("reset", userId);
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

    public async Task CreateWithMedia(string token, Guid operationId, Guid itemId, string[] tags, string mediaId, string contentType, string name, CancellationToken cancellationToken = default)
    {
        var owner = await Owner(token);
        await media.Verify(owner, mediaId, contentType, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        lock (library)
            library.CreateMediaItem(owner, operationId, itemId, tags, new(mediaId, contentType, name));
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

    public async Task<string> List(string token, CancellationToken cancellationToken = default)
    {
        var owner = await Owner(token);
        cancellationToken.ThrowIfCancellationRequested();
        lock (library)
            return JsonSerializer.Serialize(library.List(owner));
    }

    public async Task<string> ListPage(string token, string after, int limit, CancellationToken cancellationToken = default)
    {
        var owner = await Owner(token);
        cancellationToken.ThrowIfCancellationRequested();
        lock (library)
            return JsonSerializer.Serialize(library.ListPage(owner, after, limit));
    }

    public async Task<string> UpdateTags(string token, Guid operationId, Guid itemId, long baseRevision, string[] tags, CancellationToken cancellationToken = default)
    {
        var owner = await Owner(token);
        cancellationToken.ThrowIfCancellationRequested();
        lock (library)
            return JsonSerializer.Serialize(library.UpdateTags(owner, operationId, itemId, baseRevision, tags));
    }

    public async Task<string> ListTombstonesV2(string token, string after, int limit, CancellationToken cancellationToken = default)
    {
        var owner = await Owner(token);
        cancellationToken.ThrowIfCancellationRequested();
        lock (library)
            return JsonSerializer.Serialize(library.ListTombstonesV2(owner, after, limit));
    }

    public async Task<string> ListPageV2(string token, string after, int limit, CancellationToken cancellationToken = default)
    {
        var owner = await Owner(token);
        cancellationToken.ThrowIfCancellationRequested();
        lock (library)
            return JsonSerializer.Serialize(library.ListPageV2(owner, after, limit));
    }

    public async Task<long> UploadChunk(string token, Guid uploadId, long offset, byte[] chunk, CancellationToken cancellationToken = default)
        => await media.Append(await Owner(token), uploadId, offset, chunk, cancellationToken);

    public async Task<string> FinishUpload(string token, Guid uploadId, CancellationToken cancellationToken = default)
        => await media.Finish(await Owner(token), uploadId, cancellationToken);

    public async Task<byte[]> ReadMedia(string token, string mediaId, long offset, int count, CancellationToken cancellationToken = default)
        => await media.Read(await Owner(token), mediaId, offset, count, cancellationToken);

    public async Task AttachMedia(string token, Guid operationId, Guid itemId, string mediaId, string contentType, string name, CancellationToken cancellationToken = default)
    {
        var owner = await Owner(token);
        await media.Verify(owner, mediaId, contentType, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        lock (library)
            library.AttachMedia(owner, operationId, itemId, new(mediaId, contentType, name));
    }

    public async Task<string?> GetMediaInfo(string token, Guid itemId, CancellationToken cancellationToken = default)
    {
        var owner = await Owner(token);
        cancellationToken.ThrowIfCancellationRequested();
        lock (library)
        {
            var value = library.ReadMediaInfo(owner, itemId);
            return value is null ? null : JsonSerializer.Serialize(value);
        }
    }

    private async Task<string> Owner(string token)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await sessions.Require(scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>(), token);
    }
}
