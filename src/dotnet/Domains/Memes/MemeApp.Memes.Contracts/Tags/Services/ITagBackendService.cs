namespace MemeApp.Memes.Contracts;

public interface ITagBackendService
    : IComputeService
    , IBackendService
{
    [ComputeMethod]
    Task<Tag?> GetAsync(Session session, TagId id, CancellationToken cancellationToken);

    [ComputeMethod]
    Task<ImmutableList<Tag>> ListAsync(Session session, CancellationToken cancellationToken);

    [CommandHandler]
    Task<Tag> AddAsync(AddTagCommand command, CancellationToken cancellationToken);

    [CommandHandler]
    Task<Tag> RenameAsync(RenameTagCommand command, CancellationToken cancellationToken);

    [CommandHandler]
    Task DeleteAsync(DeleteTagCommand command, CancellationToken cancellationToken);
}
