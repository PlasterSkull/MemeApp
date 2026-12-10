namespace MemeApp.PrivateMetadata.Contracts;

internal enum PrivateMetadataErrorCategory : byte
{
    Unauthenticated = 1,
    InvalidContinuation = 2,
    Unavailable = 3,
}
