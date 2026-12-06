using ActualLab.Fusion;

namespace MemeApp.Demo.Contracts;

// An isolated, anonymous demo only. Never expose this interface to untrusted clients.
public interface IDemoLibrary : IComputeService
{
    [ComputeMethod]
    Task<string[]> List(CancellationToken cancellationToken = default);
    Task Add(string name, string contentType, string base64, string tags, CancellationToken cancellationToken = default);
    Task<bool> UpdateTags(int index, string expectedHash, string tags, CancellationToken cancellationToken = default);
}
