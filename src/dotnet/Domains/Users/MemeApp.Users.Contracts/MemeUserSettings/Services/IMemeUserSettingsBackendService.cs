namespace MemeApp.Users.Contracts;

public interface IMemeUserSettingsBackendService
    : IComputeService
    , IBackendService
{
    [ComputeMethod]
    Task<MemeUserSettings?> GetAsync(MemeUserId memeUserId, CancellationToken cancellationToken);

    [CommandHandler]
    Task<MemeUserSettings> UpdateAsync(UpdateMemeUserSettingsCommand command, CancellationToken cancellationToken);
}
