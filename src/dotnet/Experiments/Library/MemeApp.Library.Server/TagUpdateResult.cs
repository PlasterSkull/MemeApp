namespace MemeApp.Library.Server;

public sealed record TagUpdateResult(string Status, long Revision, string[] Base, string[] Local, string[] Remote, string[] Value);
