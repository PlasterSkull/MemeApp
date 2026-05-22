namespace MemeApp.Users.Contracts;

public interface IMemeUserBackendService
    : IComputeService
    , IBackendService
{
    [ComputeMethod]
    Task<MemeUser?> GetAsync(MemeUserId id, CancellationToken cancellationToken);

    [CommandHandler]
    Task<MemeUser> UpdateProfileAsync(UpdateMemeUserProfileCommand command, CancellationToken cancellationToken);

    [CommandHandler]
    Task DeleteAsync(DeleteMemeUserCommand command, CancellationToken cancellationToken);
}
