using System.Text.Json.Serialization;

namespace MemeApp.Sync;

// Immutable staged input only; this record does not apply or authorize a resolution.
public sealed record ReplicaDeleteDecisionV2(Guid DecisionId, Guid ConflictOperationId, Guid ResolutionOperationId,
    Guid ItemId, string Choice, string[] LocalTags, long RemoteRevision, bool RemoteDeleted,
    string[]? RemoteTags, ReplicaMedia? RemoteMedia,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? ChosenTags = null);
