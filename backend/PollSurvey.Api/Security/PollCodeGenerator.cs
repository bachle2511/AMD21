using System.Security.Cryptography;
using PollSurvey.Api.Domain;

namespace PollSurvey.Api.Security;

public static class PollCodeGenerator
{
    public const int CodeLength = Poll.CodeLength;
    public const string Alphabet = Poll.CodeAlphabet;

    public static string Generate() => RandomNumberGenerator.GetString(Alphabet, CodeLength);

    public static string? Normalize(string? code)
    {
        if (code is null || code.Length != CodeLength || code.Any(character => character > '\u007f'))
        {
            return null;
        }

        var canonical = code.ToUpperInvariant();
        return canonical.All(character => Alphabet.Contains(character)) ? canonical : null;
    }
}
