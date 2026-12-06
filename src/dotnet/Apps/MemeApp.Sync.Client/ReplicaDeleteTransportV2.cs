using MemeApp.Sync;

namespace MemeApp.Sync.Client;

// Experimental injection point only. No implementation or RPC is registered by the app.
// The binding is the replica's exact immutable account key, not necessarily a raw
// user ID. The server must construct its expected key from trusted, canonical
// server identity and authenticated subject, and compare it as part of the same
// server operation as the mutation. It must not parse or trust the supplied key.
// No real adapter exists: fail closed until a canonical identity scheme and its
// authenticated server-side enforcement are specified and implemented.
internal interface IReplicaDeleteTransportV2
{
    Task<ReplicaDeleteResultV2> Delete(string token, string expectedReplicaAccountKey, ReplicaDeleteV2 request, CancellationToken cancellationToken);
}
