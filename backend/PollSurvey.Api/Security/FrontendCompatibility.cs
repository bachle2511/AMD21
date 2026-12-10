using System.Net;

namespace PollSurvey.Api.Security;

internal sealed class FrontendCompatibility(string[] configuredOrigins, bool allowLocalHttp)
{
    public const string CorsPolicy = "FrontendCompatibility";
    private static readonly object RequestMarker = new();

    public string[] AllowedOrigins { get; } = configuredOrigins
        .Select(NormalizeOrigin)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public bool IsAllowedOrigin(HttpRequest request)
    {
        var origin = request.Headers.Origin;
        return origin.Count == 1 && origin[0] is string value &&
            AllowedOrigins.Contains(value, StringComparer.OrdinalIgnoreCase);
    }

    public bool AllowsLocalHttp(HttpContext context)
    {
        var remote = context.Connection.RemoteIpAddress;
        return allowLocalHttp && context.Request.Scheme == "http" &&
            remote is not null && IsLoopbackOrPrivateNetwork(remote) &&
            IsLoopbackHost(context.Request.Host.Host);
    }

    public static void MarkRequest(HttpContext context) => context.Items[RequestMarker] = true;

    public static bool IsCompatibilityRequest(HttpContext context) => context.Items.ContainsKey(RequestMarker);

    private static string NormalizeOrigin(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "https" && (uri.Scheme != "http" || !uri.IsLoopback)) ||
            uri.UserInfo.Length != 0 || uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            value.Contains('*') || value.Any(char.IsWhiteSpace))
        {
            throw new InvalidOperationException("FrontendCompatibility:AllowedOrigins must list exact HTTPS origins or loopback HTTP origins.");
        }

        return uri.GetLeftPart(UriPartial.Authority);
    }

    private static bool IsLoopbackOrPrivateNetwork(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return bytes[0] == 10 ||
                (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
                (bytes[0] == 192 && bytes[1] == 168);
        }

        // Docker's IPv6 unique-local ranges (fc00::/7).
        return address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 &&
            (bytes[0] & 0xFE) == 0xFC;
    }

    private static bool IsLoopbackHost(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        (IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address));
}
