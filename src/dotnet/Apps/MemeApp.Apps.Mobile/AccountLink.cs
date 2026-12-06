namespace MemeApp.Apps.Mobile;

// Parses pasted mail links only. It never navigates to the supplied address.
internal static class AccountLink
{
    public static bool TryParse(string? value, out string userId, out string token)
    {
        userId = token = "";
        if (string.IsNullOrWhiteSpace(value) || value.Length > 16384
            || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo)
            || string.IsNullOrEmpty(uri.Fragment))
            return false;

        var trimmed = value.Trim();
        var parts = trimmed[(trimmed.IndexOf('#') + 1)..].Split('&');
        if (parts.Length != 2)
            return false;
        string? id = null, secret = null;
        foreach (var part in parts)
        {
            var pair = part.Split('=', 2);
            if (pair.Length != 2 || !ValidEncoding(pair[1]))
                return false;
            var decoded = Uri.UnescapeDataString(pair[1]);
            if (string.IsNullOrWhiteSpace(decoded) || decoded.Any(char.IsControl))
                return false;
            if (pair[0] == "userId" && id is null) id = decoded;
            else if (pair[0] == "token" && secret is null) secret = decoded;
            else return false;
        }
        if (id is null || secret is null)
            return false;
        userId = id;
        token = secret;
        return true;
    }

    private static bool ValidEncoding(string value)
    {
        for (var i = 0; i < value.Length; i++)
            if (value[i] == '%' && (i + 2 >= value.Length || !Uri.IsHexDigit(value[i + 1]) || !Uri.IsHexDigit(value[i + 2])))
                return false;
            else if (value[i] == '%')
                i += 2;
        return true;
    }
}
