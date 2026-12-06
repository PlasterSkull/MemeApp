using ActualLab.Fusion;

namespace MemeApp.Local.Contracts;

// Experimental test-only contract. Tokens and passwords must never be logged.
public interface ILocalLibraryApi : IComputeService
{
    Task<bool> Register(string username, string email, string password, CancellationToken cancellationToken = default);
    Task<bool> Confirm(string userId, string code, CancellationToken cancellationToken = default);
    Task<string?> Login(string login, string password, CancellationToken cancellationToken = default);
    Task RequestPasswordReset(string email, CancellationToken cancellationToken = default);
    Task<bool> ResetPassword(string userId, string code, string password, CancellationToken cancellationToken = default);
    Task Logout(string token, CancellationToken cancellationToken = default);
    Task Create(string token, Guid operationId, Guid itemId, string[] tags, CancellationToken cancellationToken = default);
    Task<string?> Read(string token, Guid itemId, CancellationToken cancellationToken = default);
    Task<string> UpdateTags(string token, Guid operationId, Guid itemId, long baseRevision, string[] tags, CancellationToken cancellationToken = default);
}
