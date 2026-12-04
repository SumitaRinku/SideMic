namespace VoxDeck.App;

public static class BrowserUrlHelper
{
    public const string DefaultHomeUrl = "https://www.bilibili.com";

    public static string NormalizeInput(string? rawInput, string fallbackUrl = DefaultHomeUrl)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return fallbackUrl;
        }

        string trimmed = rawInput.Trim();

        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var explicitUri) &&
                (explicitUri.Scheme == Uri.UriSchemeHttp || explicitUri.Scheme == Uri.UriSchemeHttps))
            {
                return explicitUri.AbsoluteUri;
            }
        }

        bool hasWhitespace = trimmed.Any(char.IsWhiteSpace);
        if (!hasWhitespace)
        {
            bool looksLikeHost = trimmed.Contains('.') ||
                                 trimmed.StartsWith("localhost", StringComparison.OrdinalIgnoreCase);
            if (looksLikeHost)
            {
                string scheme = trimmed.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)
                    ? "http://"
                    : "https://";
                string candidate = scheme + trimmed;
                if (Uri.TryCreate(candidate, UriKind.Absolute, out var hostUri) &&
                    !string.IsNullOrWhiteSpace(hostUri.Host))
                {
                    return hostUri.AbsoluteUri;
                }
            }
        }

        return $"https://www.bing.com/search?q={Uri.EscapeDataString(trimmed)}";
    }

    public static bool IsPersistableWebUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}
