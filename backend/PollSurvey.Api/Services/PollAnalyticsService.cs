using Microsoft.EntityFrameworkCore;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Data;
using PollSurvey.Api.Domain;
using PollSurvey.Api.Security;

namespace PollSurvey.Api.Services;

public sealed class PollAnalyticsService(PollSurveyDbContext dbContext, TimeProvider timeProvider)
{
    public async Task<(AnalyticsOutcome Outcome, PollAnalyticsResponse? Analytics)> GetAnalyticsAsync(
        string code,
        string? credential,
        AnalyticsTimeRange range,
        CancellationToken cancellationToken)
    {
        var canonical = PollCodeGenerator.Normalize(code);
        if (canonical is null)
        {
            return (AnalyticsOutcome.NotFound, null);
        }

        var identity = await dbContext.Polls.Where(poll => poll.Code == canonical)
            .Select(poll => new { poll.Id, poll.OwnerHash, poll.QuestionType })
            .SingleOrDefaultAsync(cancellationToken);
        if (identity is null)
        {
            return (AnalyticsOutcome.NotFound, null);
        }

        if (string.IsNullOrEmpty(credential))
        {
            return (AnalyticsOutcome.MissingCredential, null);
        }

        if (!PollCreatorCredential.Matches(credential, identity.OwnerHash))
        {
            return (AnalyticsOutcome.InvalidCredential, null);
        }

        if (identity.QuestionType == PollQuestionType.OpenText)
        {
            return (AnalyticsOutcome.IncompatibleQuestionType, null);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var poll = await PollRowLock.Query(dbContext, identity.Id, write: false)
            .Select(poll => new { poll.Revision, poll.ExpiresAtUtc, poll.ClosedAtUtc })
            .SingleOrDefaultAsync(cancellationToken);
        if (poll is null)
        {
            return (AnalyticsOutcome.NotFound, null);
        }

        var status = PollLifecycle.Evaluate(poll.ExpiresAtUtc, poll.ClosedAtUtc, timeProvider.GetUtcNow().UtcDateTime).Status;
        var buckets = await ReadBucketsAsync(identity.Id, range, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var summary = Summarize(buckets);
        return (AnalyticsOutcome.Found, new PollAnalyticsResponse(
            canonical, PollQuestionTypes.ToApiValue(identity.QuestionType), status, range.FromUtc, range.ToUtc,
            poll.Revision, summary.TotalVotes, summary.VotesOverTime, summary.PeakVotingMinute, summary.TopOption,
            summary.TopOptionTrend));
    }

    internal async Task<PollAnalyticsResponse?> GetAnalyticsForNotifierAsync(
        string code, AnalyticsTimeRange range, CancellationToken cancellationToken)
    {
        var canonical = PollCodeGenerator.Normalize(code);
        if (canonical is null)
        {
            return null;
        }

        var identity = await dbContext.Polls.Where(poll => poll.Code == canonical)
            .Select(poll => new { poll.Id, poll.QuestionType })
            .SingleOrDefaultAsync(cancellationToken);
        if (identity is null || identity.QuestionType == PollQuestionType.OpenText)
        {
            return null;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var poll = await PollRowLock.Query(dbContext, identity.Id, write: false)
            .Select(current => new { current.Revision, current.ExpiresAtUtc, current.ClosedAtUtc })
            .SingleOrDefaultAsync(cancellationToken);
        if (poll is null)
        {
            return null;
        }

        var status = PollLifecycle.Evaluate(
            poll.ExpiresAtUtc, poll.ClosedAtUtc, timeProvider.GetUtcNow().UtcDateTime).Status;
        var buckets = await ReadBucketsAsync(identity.Id, range, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var summary = Summarize(buckets);
        return new PollAnalyticsResponse(
            canonical, PollQuestionTypes.ToApiValue(identity.QuestionType), status,
            range.FromUtc, range.ToUtc, poll.Revision, summary.TotalVotes,
            summary.VotesOverTime, summary.PeakVotingMinute, summary.TopOption, summary.TopOptionTrend);
    }

    private async Task<PollAnalyticsBucket[]> ReadBucketsAsync(
        long pollId, AnalyticsTimeRange range, CancellationToken cancellationToken)
    {
        // Stored vote timestamps have millisecond precision. Ceiling both endpoints preserves [from, to).
        var fromUtc = CeilingToMilliseconds(range.FromUtc);
        var toUtc = CeilingToMilliseconds(range.ToUtc);
        var anchorUtc = range.FromUtc.AddTicks(-(range.FromUtc.Ticks % TimeSpan.TicksPerMinute));

        var groupedVotes = dbContext.Votes
            .Where(vote => vote.PollId == pollId && vote.VotedAtUtc >= fromUtc && vote.VotedAtUtc < toUtc)
            .GroupBy(vote => new
            {
                MinuteOffset = EF.Functions.DateDiffMinute(anchorUtc, vote.VotedAtUtc),
                vote.OptionNumber
            })
            .Select(bucket => new { bucket.Key.MinuteOffset, bucket.Key.OptionNumber, Votes = bucket.LongCount() });

        var rows = await (
            from bucket in groupedVotes
            join option in dbContext.PollOptions.Where(option => option.PollId == pollId)
                on bucket.OptionNumber equals option.OptionNumber
            select new { bucket.MinuteOffset, bucket.OptionNumber, option.Label, bucket.Votes })
            .ToListAsync(cancellationToken);

        return rows.Select(row => new PollAnalyticsBucket(
            anchorUtc.AddMinutes(row.MinuteOffset), row.OptionNumber, row.Label, row.Votes)).ToArray();
    }

    public static (
        long TotalVotes,
        IReadOnlyList<PollMinuteVotes> VotesOverTime,
        PollMinuteVotes? PeakVotingMinute,
        PollAnalyticsTopOption? TopOption,
        IReadOnlyList<PollMinuteVotes> TopOptionTrend) Summarize(IReadOnlyList<PollAnalyticsBucket> buckets)
    {
        var populated = buckets.Where(bucket => bucket.Votes > 0);
        var votesOverTime = BuildMinuteSeries(populated);
        var peakVotingMinute = votesOverTime.OrderByDescending(minute => minute.Votes)
            .ThenBy(minute => minute.MinuteUtc).FirstOrDefault();
        var topOption = populated.GroupBy(bucket => bucket.OptionNumber)
            .Select(option => new PollAnalyticsTopOption(option.Key, option.First().Label, option.Sum(bucket => bucket.Votes)))
            .OrderByDescending(option => option.Votes).ThenBy(option => option.OptionNumber).FirstOrDefault();

        PollMinuteVotes[] topOptionTrend = topOption is null
            ? []
            : BuildMinuteSeries(populated.Where(bucket => bucket.OptionNumber == topOption.OptionNumber));

        return (votesOverTime.Sum(minute => minute.Votes), votesOverTime, peakVotingMinute, topOption, topOptionTrend);
    }

    private static PollMinuteVotes[] BuildMinuteSeries(IEnumerable<PollAnalyticsBucket> buckets) =>
        buckets.GroupBy(bucket => bucket.MinuteUtc)
            .OrderBy(minute => minute.Key)
            .Select(minute => new PollMinuteVotes(minute.Key, minute.Sum(bucket => bucket.Votes)))
            .ToArray();

    private static DateTime CeilingToMilliseconds(DateTime timeUtc)
    {
        var fraction = timeUtc.Ticks % TimeSpan.TicksPerMillisecond;
        return fraction == 0 ? timeUtc : timeUtc.AddTicks(TimeSpan.TicksPerMillisecond - fraction);
    }
}

public enum AnalyticsOutcome
{
    Found,
    MissingCredential,
    InvalidCredential,
    NotFound,
    IncompatibleQuestionType
}

public readonly record struct PollAnalyticsBucket(DateTime MinuteUtc, byte OptionNumber, string Label, long Votes);
