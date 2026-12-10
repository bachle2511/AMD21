using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Services;
using Xunit;

namespace PollSurvey.UnitTests;

public sealed class PollValidatorTests
{
    private static readonly CreatePollRequest ValidRequest = new()
    {
        Question = "Which day works best for the demo?",
        Options = ["Friday", "Saturday"]
    };

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    public void AcceptsBothOptionCountBoundaries(int optionCount)
    {
        var request = ValidRequest with { Options = CreateOptions(optionCount) };

        Assert.Empty(PollValidator.Validate(request));
    }

    [Fact]
    public void AppliesLengthLimitsAfterTrimming()
    {
        var request = ValidRequest with
        {
            Question = $"  {new string('Q', 300)}  ",
            Options = [$"  {new string('A', 100)}  ", "Second choice"]
        };

        Assert.Empty(PollValidator.Validate(request));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \t ")]
    public void RejectsMissingOrBlankQuestion(string? question)
    {
        var request = ValidRequest with { Question = question };

        Assert.Contains("question", PollValidator.Validate(request).Keys);
    }

    [Fact]
    public void RejectsQuestionLongerThanThreeHundredCharacters()
    {
        var request = ValidRequest with { Question = new string('Q', 301) };

        Assert.Contains("question", PollValidator.Validate(request).Keys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    public void RejectsMissingOrOutOfRangeOptionCount(int? optionCount)
    {
        var request = ValidRequest with { Options = optionCount is int count ? CreateOptions(count) : null };

        Assert.Contains("options", PollValidator.Validate(request).Keys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \t ")]
    public void RejectsNullOrBlankOptions(string? option)
    {
        var request = ValidRequest with { Options = [option, "Second choice"] };

        Assert.Contains("options", PollValidator.Validate(request).Keys);
    }

    [Fact]
    public void RejectsOptionLongerThanOneHundredCharacters()
    {
        var request = ValidRequest with { Options = [new string('A', 101), "Second choice"] };

        Assert.Contains("options", PollValidator.Validate(request).Keys);
    }

    [Fact]
    public void RejectsDuplicateOptionsAfterTrimmingAndIgnoringCase()
    {
        var request = ValidRequest with { Options = ["Friday", "  fRiDaY  "] };

        Assert.Contains("options", PollValidator.Validate(request).Keys);
    }

    [Theory]
    [InlineData(null, "questionType")]
    [InlineData("yesNo", "options")]
    [InlineData("rating", "options")]
    [InlineData("openText", "options")]
    public void RejectsInvalidQuestionTypesOrIncompatibleCustomOptions(string? questionType, string errorField)
    {
        var request = ValidRequest with { QuestionType = questionType };

        Assert.Contains(errorField, PollValidator.Validate(request).Keys);
    }

    private static string[] CreateOptions(int count) =>
        Enumerable.Range(1, count).Select(number => $"Option {number}").ToArray();
}
