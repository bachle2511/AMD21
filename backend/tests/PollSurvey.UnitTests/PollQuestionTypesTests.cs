using System.Text.Json;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Domain;
using PollSurvey.Api.Services;
using Xunit;

namespace PollSurvey.UnitTests;

public sealed class PollQuestionTypesTests
{
    [Fact]
    public void LegacyJsonUsesSingleChoiceWhenTheFieldIsMissing()
    {
        var request = JsonSerializer.Deserialize<CreatePollRequest>(
            """{"question":"Which day?","options":["Friday","Saturday"]}""", JsonSerializerOptions.Web)!;

        Assert.Equal("singleChoice", request.QuestionType);
        Assert.Empty(PollValidator.Validate(request));
    }

    [Theory]
    [InlineData("singleChoice", PollQuestionType.SingleChoice)]
    [InlineData("yesNo", PollQuestionType.YesNo)]
    [InlineData("rating", PollQuestionType.Rating)]
    [InlineData("openText", PollQuestionType.OpenText)]
    public void MapsEachSupportedApiValueToTheExistingEnum(string value, PollQuestionType expected)
    {
        Assert.True(PollQuestionTypes.TryParse(value, out var questionType));
        Assert.Equal(expected, questionType);
        Assert.Equal(value, PollQuestionTypes.ToApiValue(questionType));
    }

    [Theory]
    [InlineData("")]
    [InlineData("YesNo")]
    [InlineData("3")]
    [InlineData("multipleChoice")]
    public void RejectsUnknownQuestionTypes(string value)
    {
        var request = new CreatePollRequest { Question = "Choose a day", QuestionType = value };

        Assert.Contains("questionType", PollValidator.Validate(request).Keys);
    }

    [Theory]
    [InlineData("yesNo")]
    [InlineData("rating")]
    [InlineData("openText")]
    public void FixedOrTextTypesRequireNoClientOptions(string value)
    {
        var request = new CreatePollRequest { Question = "How was the demo?", QuestionType = value };

        Assert.Empty(PollValidator.Validate(request));
        Assert.Contains("options", PollValidator.Validate(request with { Options = [] }).Keys);
    }

    [Fact]
    public void RatingAverageWeightsTheRatingByTheNumberOfVotes()
    {
        var average = PollVotingService.CalculateAverageRating(
        [
            new(1, "1", 1),
            new(2, "2", 0),
            new(3, "3", 2),
            new(4, "4", 0),
            new(5, "5", 3)
        ]);

        Assert.Equal(3.67m, average);
    }

    [Fact]
    public void EmptyRatingDistributionHasNoAverage()
    {
        Assert.Null(PollVotingService.CalculateAverageRating([new(1, "1", 0), new(2, "2", 0)]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\n ")]
    public void RejectsBlankOpenTextAnswers(string? answer)
    {
        Assert.Null(PollVotingService.NormalizeOpenTextAnswer(answer));
    }

    [Fact]
    public void TrimsBeforeMeasuringTheOpenTextLimit()
    {
        var answer = new string('x', 1000);

        Assert.Equal(answer, PollVotingService.NormalizeOpenTextAnswer($"  {answer}\r\n"));
        Assert.Null(PollVotingService.NormalizeOpenTextAnswer(answer + "x"));
    }
}
