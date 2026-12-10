using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Services;
using Xunit;

namespace PollSurvey.UnitTests;

public sealed class PollAnalyticsTests
{
    private static readonly DateTimeOffset Now = new(2030, 1, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DefaultRangeIsTheLastTwentyFourHours()
    {
        Assert.True(AnalyticsTimeRange.TryCreate(null, null, Now, out var range));

        Assert.Equal(Now.UtcDateTime.AddDays(-1), range.FromUtc);
        Assert.Equal(Now.UtcDateTime, range.ToUtc);
        Assert.Equal(DateTimeKind.Utc, range.FromUtc.Kind);
    }

    [Fact]
    public void ResolvesEitherOmittedBoundAndNormalizesOffsets()
    {
        Assert.True(AnalyticsTimeRange.TryCreate("2030-01-08T18:00:00+07:00", null, Now, out var fromOnly));
        Assert.True(AnalyticsTimeRange.TryCreate(null, "2030-01-08T18:00:00+07:00", Now, out var toOnly));

        Assert.Equal(Now.UtcDateTime.AddHours(-1), fromOnly.FromUtc);
        Assert.Equal(Now.UtcDateTime, fromOnly.ToUtc);
        Assert.Equal(Now.UtcDateTime.AddHours(-25), toOnly.FromUtc);
        Assert.Equal(Now.UtcDateTime.AddHours(-1), toOnly.ToUtc);
    }

    [Fact]
    public void AcceptsExactlySevenDaysAndPreservesFractionalBounds()
    {
        Assert.True(AnalyticsTimeRange.TryCreate(
            "2030-01-01T12:00:00.0000001Z", "2030-01-08T12:00:00.0000001Z", Now, out var range));

        Assert.Equal(TimeSpan.FromDays(7), range.ToUtc - range.FromUtc);
        Assert.Equal(Now.UtcDateTime.AddTicks(1), range.ToUtc);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData(null, " ")]
    [InlineData("2030-01-08", null)]
    [InlineData("2030-01-08T00:00:00", null)]
    [InlineData("not-a-time", null)]
    [InlineData("2030-01-08T12:00:00Z", null)]
    [InlineData("2030-01-08T12:00:01Z", "2030-01-08T12:00:00Z")]
    [InlineData("2030-01-01T11:59:59.9999999Z", null)]
    [InlineData(null, "0001-01-01T00:00:00Z")]
    public void RejectsInvalidBounds(string? from, string? to)
    {
        Assert.False(AnalyticsTimeRange.TryCreate(from, to, Now, out _));
    }

    [Fact]
    public void EmptyDataHasNoPeakOrLeadingOption()
    {
        var result = PollAnalyticsService.Summarize([]);

        Assert.Equal(0, result.TotalVotes);
        Assert.Empty(result.VotesOverTime);
        Assert.Null(result.PeakVotingMinute);
        Assert.Null(result.TopOption);
        Assert.Empty(result.TopOptionTrend);
    }

    [Fact]
    public void SummaryIsChronologicalAndBreaksThePeakTieByEarliestMinute()
    {
        var minute = Now.UtcDateTime;
        var result = PollAnalyticsService.Summarize(
        [
            new(minute.AddMinutes(2), 1, "Alpha", 1),
            new(minute.AddMinutes(1), 2, "Beta", 3),
            new(minute, 2, "Beta", 1),
            new(minute.AddMinutes(2), 2, "Beta", 1),
            new(minute, 1, "Alpha", 2)
        ]);

        PollMinuteVotes[] timeline = [new(minute, 3), new(minute.AddMinutes(1), 3), new(minute.AddMinutes(2), 2)];
        PollMinuteVotes[] trend = [new(minute, 1), new(minute.AddMinutes(1), 3), new(minute.AddMinutes(2), 1)];
        Assert.Equal(8, result.TotalVotes);
        Assert.Equal(timeline, result.VotesOverTime);
        Assert.Equal(timeline[0], result.PeakVotingMinute);
        Assert.Equal(new PollAnalyticsTopOption(2, "Beta", 5), result.TopOption);
        Assert.Equal(trend, result.TopOptionTrend);
        Assert.Equal(trend.Sum(point => point.Votes), result.TopOption!.Votes);
    }

    [Fact]
    public void ALeadingOptionTieUsesTheSmallestNumberAndOnlyItsOwnTrend()
    {
        var minute = Now.UtcDateTime;
        var result = PollAnalyticsService.Summarize(
        [
            new(minute, 2, "Beta", 2),
            new(minute.AddMinutes(3), 1, "Alpha", 2)
        ]);

        Assert.Equal(new PollAnalyticsTopOption(1, "Alpha", 2), result.TopOption);
        Assert.Equal(new PollMinuteVotes(minute.AddMinutes(3), 2), Assert.Single(result.TopOptionTrend));
        Assert.Equal(2, result.VotesOverTime.Count);
    }
}
