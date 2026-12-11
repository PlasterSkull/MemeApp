namespace MemeApp.PrivateMetadata.Contracts;

// An internal field representation, not a choice of public transport.
internal static class PrivateMetadataRequestDecoder
{
    public static bool TryDecode(
        IEnumerable<KeyValuePair<string, object?>> fields,
        out PrivateMetadataRequest? request)
    {
        request = null;
        string? continuation = null;
        bool seenContinuation = false;
        foreach (var field in fields)
        {
            if (field.Key != "continuation" || seenContinuation
                || (field.Value is not null && field.Value is not string))
            {
                return false;
            }

            seenContinuation = true;
            continuation = (string?)field.Value;
        }

        request = new PrivateMetadataRequest(continuation);
        return true;
    }
}
