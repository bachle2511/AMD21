using PollSurvey.Api.Security;
using Xunit;

namespace PollSurvey.UnitTests;

public sealed class PollCodeGeneratorTests
{
    [Fact]
    public void GenerateReturnsEightCanonicalCrockfordBase32Characters()
    {
        for (var index = 0; index < 16; index++)
        {
            var code = PollCodeGenerator.Generate();

            Assert.Matches("^[0123456789ABCDEFGHJKMNPQRSTVWXYZ]{8}$", code);
            Assert.Equal(code, PollCodeGenerator.Normalize(code));
        }
    }

    [Theory]
    [InlineData("7K3M9Q2B")]
    [InlineData("7k3m9q2b")]
    [InlineData("7k3M9q2B")]
    public void NormalizeReturnsCanonicalUppercaseCode(string code)
    {
        Assert.Equal("7K3M9Q2B", PollCodeGenerator.Normalize(code));
    }

    [Theory]
    [InlineData("")]
    [InlineData("7K3M9Q2")]
    [InlineData("7K3M9Q2BC")]
    [InlineData("7K3M9Q2I")]
    [InlineData("7K3M9Q2L")]
    [InlineData("7K3M9Q2O")]
    [InlineData("7K3M9Q2U")]
    [InlineData("7K3M9Q2-")]
    [InlineData("7K3M9Q2 ")]
    [InlineData("7K3M9Q2ſ")]
    public void NormalizeRejectsInvalidCodes(string code)
    {
        Assert.Null(PollCodeGenerator.Normalize(code));
    }
}
