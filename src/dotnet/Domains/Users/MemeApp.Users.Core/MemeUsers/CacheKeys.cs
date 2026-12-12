using MemeApp.Infrastructure.Caching.Contracts;

namespace MemeApp.Users.Core;

internal static class CacheKeys
{
    public static CacheKey Verifier(Guid challengeId) => new("confirmation-code-sha256", challengeId.ToString("N"));
}
