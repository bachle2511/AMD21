using System.Diagnostics.CodeAnalysis;

namespace PollSurvey.Api.Security;

internal static class PollRequestOrigin
{
    public static bool IsAllowed(HttpRequest request)
    {
        if (request.Headers.TryGetValue("Origin", out var values))
        {
            return values.Count == 1 &&
                TryParseOrigin(values[0], out var origin) &&
                Uri.TryCreate($"{request.Scheme}://{request.Host.ToUriComponent()}", UriKind.Absolute, out var target) &&
                string.Equals(origin.Scheme, target.Scheme, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(origin.IdnHost, target.IdnHost, StringComparison.OrdinalIgnoreCase) &&
                origin.Port == target.Port;
        }

        if (request.Headers.TryGetValue("Sec-Fetch-Site", out var fetchSite))
        {
            return fetchSite.Count == 1 && (fetchSite[0] is "same-origin" or "none");
        }

        return !request.Headers.ContainsKey("Sec-Fetch-Mode") &&
            !request.Headers.ContainsKey("Sec-Fetch-Dest") &&
            !request.Headers.ContainsKey("Sec-Fetch-User");
    }

    private static bool TryParseOrigin(string? value, [NotNullWhen(true)] out Uri? origin)
    {
        origin = null;
        if (value is null)
        {
            return false;
        }

        var schemeEnd = value.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0 || value.Any(char.IsWhiteSpace) ||
            value.AsSpan(schemeEnd + 3).IndexOfAny("/\\?#@,%") >= 0)
        {
            return false;
        }

        return Uri.TryCreate(value, UriKind.Absolute, out origin);
    }
}
