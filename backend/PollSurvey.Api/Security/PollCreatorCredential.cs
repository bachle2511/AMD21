using System.Buffers.Text;
using System.Security.Cryptography;

namespace PollSurvey.Api.Security;

public sealed class PollCreatorCredential
{
    public const string CookieName = "poll-creator";

    private const int TokenLength = 32;
    private const int EncodedTokenLength = 43;

    private PollCreatorCredential(string value, byte[] hash)
    {
        Value = value;
        Hash = hash;
    }

    internal string Value { get; }
    internal byte[] Hash { get; }

    internal static PollCreatorCredential Generate()
    {
        var bytes = RandomNumberGenerator.GetBytes(TokenLength);
        return new PollCreatorCredential(Base64Url.EncodeToString(bytes), SHA256.HashData(bytes));
    }

    public static bool Matches(string? credential, byte[] ownerHash)
    {
        if (credential is not { Length: EncodedTokenLength } || ownerHash.Length != SHA256.HashSizeInBytes)
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[TokenLength];
        try
        {
            if (!Base64Url.TryDecodeFromChars(credential, bytes, out var bytesWritten) ||
                bytesWritten != bytes.Length ||
                !string.Equals(credential, Base64Url.EncodeToString(bytes), StringComparison.Ordinal))
            {
                return false;
            }
        }
        catch (FormatException)
        {
            return false;
        }

        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(bytes, hash);
        return CryptographicOperations.FixedTimeEquals(hash, ownerHash);
    }
}
