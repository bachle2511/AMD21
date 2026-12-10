using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using PollSurvey.Api.Security;
using Xunit;

namespace PollSurvey.UnitTests;

public sealed class PollCreatorCredentialTests
{
    [Fact]
    public void ValidCredentialMatchesHashOfDecodedBytes()
    {
        byte[] rawCredential = new byte[32];
        rawCredential[0] = 42;
        var token = WebEncoders.Base64UrlEncode(rawCredential);

        Assert.True(PollCreatorCredential.Matches(token, SHA256.HashData(rawCredential)));
    }

    [Fact]
    public void AnotherCredentialAndMalformedOwnerHashAreRejected()
    {
        byte[] rawCredential = new byte[32];
        byte[] differentCredential = new byte[32];
        differentCredential[0] = 1;
        var token = WebEncoders.Base64UrlEncode(rawCredential);

        Assert.False(PollCreatorCredential.Matches(token, SHA256.HashData(differentCredential)));
        Assert.False(PollCreatorCredential.Matches(token, new byte[31]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-credential")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB")]
    public void AbsentMalformedAndNoncanonicalCredentialsAreRejected(string? credential)
    {
        Assert.False(PollCreatorCredential.Matches(credential, SHA256.HashData(new byte[32])));
    }
}
