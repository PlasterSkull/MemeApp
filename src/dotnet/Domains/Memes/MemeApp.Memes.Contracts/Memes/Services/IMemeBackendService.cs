namespace MemeApp.Memes.Contracts;

public interface IMemeBackendService
    : IComputeService
    , IBackendService
{
    [ComputeMethod]
    Task<Meme?> GetAsync(Session session, MemeId id, CancellationToken cancellationToken);

    [ComputeMethod]
    Task<ImmutableList<Meme>> ListAsync(Session session, MemeFilter filter, CancellationToken cancellationToken);

    [ComputeMethod]
    Task<ImmutableList<Meme>> ListDraftsAsync(MemeUserId ownerId, CancellationToken cancellationToken);

    [CommandHandler]
    Task<Meme> AddAsync(AddMemeCommand command, CancellationToken cancellationToken);

    [CommandHandler]
    Task<Meme> UpdateAsync(UpdateMemeCommand command, CancellationToken cancellationToken);

    [CommandHandler]
    Task DeleteAsync(DeleteMemeCommand command, CancellationToken cancellationToken);

    [CommandHandler]
    Task AddTagsAsync(AddMemeTagsCommand command, CancellationToken cancellationToken);

    [CommandHandler]
    Task RemoveTagsAsync(RemoveMemeTagsCommand command, CancellationToken cancellationToken);
}
