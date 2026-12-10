using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Services;
using Xunit;

namespace PollSurvey.UnitTests;

public sealed class PollVotingTests
{
    [Theory]
    [InlineData(int.MinValue, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(6, true)]
    [InlineData(7, false)]
    [InlineData(int.MaxValue, false)]
    public void ValidatesOptionNumberBeforeConvertingToByte(int optionNumber, bool expected)
    {
        Assert.Equal(expected, PollVotingService.IsValidOptionNumber(optionNumber));
    }

    [Fact]
    public void ResultsIncludeAllOptionsAndTheirShareOfTheTotal()
    {
        var result = PollVotingService.CalculateTotals(
        [
            new(1, "Friday", 2),
            new(2, "Saturday", 1),
            new(3, "Sunday", 0)
        ]);

        Assert.Equal(3, result.TotalVotes);
        Assert.Equal<PollOptionResultResponse>(
        [
            new(1, "Friday", 2, 66.67m),
            new(2, "Saturday", 1, 33.33m),
            new(3, "Sunday", 0, 0m)
        ], result.Options);
    }

    [Fact]
    public void EmptyBallotReportsZeroForEveryOption()
    {
        var result = PollVotingService.CalculateTotals([new(1, "Friday", 0), new(2, "Saturday", 0)]);

        Assert.Equal(0, result.TotalVotes);
        Assert.Equal(2, result.Options.Count);
        Assert.All(result.Options, option =>
        {
            Assert.Equal(0, option.Votes);
            Assert.Equal(0m, option.Percentage);
        });
    }

    [Fact]
    public void PercentagesRoundMidpointsAwayFromZero()
    {
        Assert.Equal(3.13m, PollVotingService.CalculatePercentage(1, 32));
        Assert.Equal(100m, PollVotingService.CalculatePercentage(15, 15));
    }
}
