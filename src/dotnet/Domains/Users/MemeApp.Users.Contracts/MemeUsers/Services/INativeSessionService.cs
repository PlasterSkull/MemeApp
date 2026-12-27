namespace MemeApp.Users.Contracts;

// The native app uses a server-created Fusion session independently of browser cookies.
public interface INativeSessionService : IComputeService
{
    Task<Session> CreateAsync(CancellationToken cancellationToken);
    Task<Session> ValidateAsync(Session session, CancellationToken cancellationToken);
}
