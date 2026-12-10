namespace MemeApp.Sync;

public static class ThreeWayMerge
{
    public static FieldMerge<T> Field<T>(T @base, T local, T remote, IEqualityComparer<T>? comparer = null)
    {
        comparer ??= EqualityComparer<T>.Default;
        if (comparer.Equals(local, remote))
            return new(@base, local, remote, local, false);
        if (comparer.Equals(local, @base))
            return new(@base, local, remote, remote, false);
        if (comparer.Equals(remote, @base))
            return new(@base, local, remote, local, false);
        return new(@base, local, remote, default, true);
    }

    // Tags are identifiers, not free-text fields: independent additions and removals merge.
    // A rename is represented by remove + add, never inferred from two snapshots.
    public static string[] Tags(IEnumerable<string> @base, IEnumerable<string> local, IEnumerable<string> remote)
    {
        var original = Canonicalize(@base);
        var left = Canonicalize(local);
        var right = Canonicalize(remote);
        var names = original.Keys.Concat(left.Keys).Concat(right.Keys).Distinct(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var name in names)
        {
            var merged = Field(original.ContainsKey(name), left.ContainsKey(name), right.ContainsKey(name));
            if (merged.Value)
            {
                var spellings = new[] { original.GetValueOrDefault(name), left.GetValueOrDefault(name), right.GetValueOrDefault(name) };
                result.Add(original.GetValueOrDefault(name)
                    ?? spellings.OfType<string>().OrderBy(x => x, StringComparer.Ordinal).First());
            }
        }
        return result.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ThenBy(x => x, StringComparer.Ordinal).ToArray();
    }

    private static Dictionary<string, string> Canonicalize(IEnumerable<string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags)
        {
            ArgumentNullException.ThrowIfNull(tag);
            var value = tag.Trim();
            if (value.Length == 0)
                continue;
            if (!result.TryGetValue(value, out var current) || StringComparer.Ordinal.Compare(value, current) < 0)
                result[value] = value;
        }
        return result;
    }
}
