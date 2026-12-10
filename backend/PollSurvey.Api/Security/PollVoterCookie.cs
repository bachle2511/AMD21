using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace PollSurvey.Api.Security;

public sealed class PollVoterCookie(IDataProtectionProvider protectionProvider)
{
    public const string Name = "__Host-poll-voter";

    private const int TokenLength = 32;
    private const int MaxProtectedLength = 512;
    private readonly IDataProtector _protector = protectionProvider.CreateProtector("PollSurvey.Api.VoterCookie.v1");

    public void EnsureIssued(HttpContext context)
    {
        if (!context.Request.IsHttps || GetVoterHash(context.Request) is not null)
        {
            return;
        }

        var protectedToken = _protector.Protect(RandomNumberGenerator.GetBytes(TokenLength));
        context.Response.Cookies.Append(Name, Base64Url.EncodeToString(protectedToken), new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = "/"
        });
    }

    public byte[]? GetVoterHash(HttpRequest request)
    {
        if (!request.Cookies.TryGetValue(Name, out var encoded) ||
            encoded is not { Length: > 0 and <= MaxProtectedLength })
        {
            return null;
        }

        Span<byte> protectedToken = stackalloc byte[Base64Url.GetMaxDecodedLength(encoded.Length)];
        try
        {
            if (!Base64Url.TryDecodeFromChars(encoded, protectedToken, out var bytesWritten))
            {
                return null;
            }

            var token = _protector.Unprotect(protectedToken[..bytesWritten].ToArray());
            return token.Length == TokenLength ? SHA256.HashData(token) : null;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
