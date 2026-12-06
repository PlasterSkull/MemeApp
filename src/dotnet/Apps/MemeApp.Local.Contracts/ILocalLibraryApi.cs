using ActualLab.Fusion;

namespace MemeApp.Local.Contracts;

// Experimental test-only contract. Tokens and passwords must never be logged.
public interface ILocalLibraryApi : IComputeService
{
    Task<bool> Register(string username, string email, string password, CancellationToken cancellationToken = default);
    Task<bool> Confirm(string userId, string code, CancellationToken cancellationToken = default);
    Task ResendConfirmation(string email, CancellationToken cancellationToken = default);
    Task<string?> Login(string login, string password, CancellationToken cancellationToken = default);
    Task<string> WhoAmI(string token, CancellationToken cancellationToken = default);
    Task RequestPasswordReset(string email, CancellationToken cancellationToken = default);
    Task<bool> ResetPassword(string userId, string code, string password, CancellationToken cancellationToken = default);
    Task Logout(string token, CancellationToken cancellationToken = default);
    Task Create(string token, Guid operationId, Guid itemId, string[] tags, CancellationToken cancellationToken = default);
    Task CreateWithMedia(string token, Guid operationId, Guid itemId, string[] tags, string mediaId, string contentType, string name, CancellationToken cancellationToken = default);
    Task<string?> Read(string token, Guid itemId, CancellationToken cancellationToken = default);
    Task<string> List(string token, CancellationToken cancellationToken = default);
    Task<string> ListPage(string token, string after, int limit, CancellationToken cancellationToken = default);
    Task<string> ListTombstonesV2(string token, string after, int limit, CancellationToken cancellationToken = default);
    Task<string> ListPageV2(string token, string after, int limit, CancellationToken cancellationToken = default);
    Task<string> UpdateTags(string token, Guid operationId, Guid itemId, long baseRevision, string[] tags, CancellationToken cancellationToken = default);
    Task<long> UploadChunk(string token, Guid uploadId, long offset, byte[] chunk, CancellationToken cancellationToken = default);
    Task<string> FinishUpload(string token, Guid uploadId, CancellationToken cancellationToken = default);
    Task<byte[]> ReadMedia(string token, string mediaId, long offset, int count, CancellationToken cancellationToken = default);
    Task AttachMedia(string token, Guid operationId, Guid itemId, string mediaId, string contentType, string name, CancellationToken cancellationToken = default);
    Task<string?> GetMediaInfo(string token, Guid itemId, CancellationToken cancellationToken = default);
}
