namespace MemeApp.Demo.Contracts;

public static class TagSearch
{
    public static bool Matches(string itemTags, string query)
    {
        var existing = Split(itemTags);
        return Split(query).All(tag => existing.Contains(tag, StringComparer.OrdinalIgnoreCase));
    }

    private static string[] Split(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
