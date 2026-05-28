namespace MemeApp.Memes.Contracts;

public record MemeFilter(IReadOnlyList<TagId>? TagIds = null);
