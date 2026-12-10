using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Data;
using PollSurvey.Api.Domain;
using PollSurvey.Api.Security;

namespace PollSurvey.Api.Services;

public sealed partial class PollVotingService(
    PollSurveyDbContext dbContext,
    TimeProvider timeProvider,
    PollResultsNotifier notifier)
{
    private const string VoteVoterIndexName = "UX_Votes_PollId_VoterHash";

    public async Task<(VoteOutcome Outcome, VoteResponse? Vote)> VoteAsync(
        string code,
        byte optionNumber,
        byte[]? voterHash,
        CancellationToken cancellationToken)
    {
        if (!IsValidOptionNumber(optionNumber))
        {
            return (VoteOutcome.InvalidOption, null);
        }

        var pollId = await FindPollIdAsync(code, cancellationToken);
        if (pollId is null)
        {
            return (VoteOutcome.NotFound, null);
        }

        if (voterHash is not { Length: 32 })
        {
            return (VoteOutcome.InvalidVoter, null);
        }

        PollResultsResponse snapshot;
        DateTime votedAtUtc;
        await using (var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken))
        {
            var poll = await LockPollAsync(pollId.Value, write: true, cancellationToken);
            if (poll is null)
            {
                return (VoteOutcome.NotFound, null);
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            if (PollLifecycle.Evaluate(poll.ExpiresAtUtc, poll.ClosedAtUtc, now).IsClosed)
            {
                return (VoteOutcome.Closed, null);
            }

            var maximumOptionNumber = PollQuestionTypes.GetMaximumOptionNumber(poll.QuestionType);
            if (maximumOptionNumber == 0)
            {
                return (VoteOutcome.IncompatibleQuestionType, null);
            }

            if (optionNumber > maximumOptionNumber || !await dbContext.PollOptions.AnyAsync(
                option => option.PollId == poll.Id && option.OptionNumber == optionNumber, cancellationToken))
            {
                return (VoteOutcome.InvalidOption, null);
            }

            var hasVoted = await dbContext.Votes.AnyAsync(
                vote => vote.PollId == poll.Id && vote.VoterHash == voterHash, cancellationToken);
            if (hasVoted)
            {
                return (VoteOutcome.Duplicate, null);
            }

            votedAtUtc = PollLifecycle.TruncateToMilliseconds(now);
            var vote = new Vote
            {
                PollId = poll.Id,
                OptionNumber = optionNumber,
                VoterHash = voterHash,
                VotedAtUtc = votedAtUtc
            };

            dbContext.Votes.Add(vote);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (IsUniqueIndexViolation(exception, VoteVoterIndexName))
            {
                return (VoteOutcome.Duplicate, null);
            }
            finally
            {
                dbContext.Entry(vote).State = EntityState.Detached;
            }

            await IncrementRevisionAsync(poll, cancellationToken);
            snapshot = await ReadResultsSnapshotAsync(poll, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await notifier.PublishAsync(snapshot);
        return (VoteOutcome.Accepted, new VoteResponse(true, votedAtUtc));
    }

    public async Task<CloseOutcome> CloseAsync(
        string code,
        string? creatorCredential,
        CancellationToken cancellationToken)
    {
        var pollId = await FindPollIdAsync(code, cancellationToken);
        if (pollId is null)
        {
            return CloseOutcome.NotFound;
        }

        if (string.IsNullOrEmpty(creatorCredential))
        {
            return CloseOutcome.MissingCredential;
        }

        PollResultsResponse snapshot;
        await using (var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken))
        {
            var poll = await LockPollAsync(pollId.Value, write: true, cancellationToken);
            if (poll is null)
            {
                return CloseOutcome.NotFound;
            }

            if (!PollCreatorCredential.Matches(creatorCredential, poll.OwnerHash))
            {
                return CloseOutcome.InvalidCredential;
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            if (PollLifecycle.Evaluate(poll.ExpiresAtUtc, poll.ClosedAtUtc, now).IsClosed)
            {
                return CloseOutcome.Closed;
            }

            snapshot = await RecordClosureAsync(poll, PollLifecycle.TruncateToMilliseconds(now), now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await notifier.PublishAsync(snapshot, pollClosed: true);
        return CloseOutcome.Closed;
    }

    public async Task<bool> FinalizeExpiryAsync(long pollId, CancellationToken cancellationToken)
    {
        PollResultsResponse snapshot;
        await using (var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken))
        {
            var poll = await LockPollAsync(pollId, write: true, cancellationToken);
            if (poll is not { ClosedAtUtc: null, ExpiresAtUtc: DateTime expiry })
            {
                return false;
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            if (now < expiry)
            {
                return false;
            }

            snapshot = await RecordClosureAsync(poll, expiry, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await notifier.PublishAsync(snapshot, pollClosed: true);
        return true;
    }

    public async Task<PollResultsResponse?> GetResultsAsync(string code, CancellationToken cancellationToken)
    {
        var pollId = await FindPollIdAsync(code, cancellationToken);
        if (pollId is null)
        {
            return null;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var poll = await LockPollAsync(pollId.Value, write: false, cancellationToken);
        if (poll is null)
        {
            return null;
        }

        var snapshot = await ReadResultsSnapshotAsync(poll, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return snapshot;
    }

    private async Task IncrementRevisionAsync(Poll poll, CancellationToken cancellationToken)
    {
        var revision = checked(poll.Revision + 1);
        await dbContext.Polls.Where(current => current.Id == poll.Id).ExecuteUpdateAsync(
            updates => updates.SetProperty(current => current.Revision, revision), cancellationToken);
        poll.Revision = revision;
    }

    private async Task<PollResultsResponse> RecordClosureAsync(
        Poll poll,
        DateTime closedAtUtc,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        var revision = checked(poll.Revision + 1);
        await dbContext.Polls.Where(current => current.Id == poll.Id).ExecuteUpdateAsync(updates => updates
            .SetProperty(current => current.ClosedAtUtc, closedAtUtc)
            .SetProperty(current => current.Revision, revision), cancellationToken);
        poll.ClosedAtUtc = closedAtUtc;
        poll.Revision = revision;
        return await ReadResultsSnapshotAsync(poll, utcNow, cancellationToken);
    }

    private async Task<PollResultsResponse> ReadResultsSnapshotAsync(
        Poll poll,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        var state = PollLifecycle.Evaluate(poll.ExpiresAtUtc, poll.ClosedAtUtc, utcNow);
        var questionType = PollQuestionTypes.ToApiValue(poll.QuestionType);
        if (poll.QuestionType == PollQuestionType.OpenText)
        {
            var responseCount = await dbContext.OpenTextResponses.LongCountAsync(
                response => response.PollId == poll.Id, cancellationToken);
            return new PollResultsResponse(poll.Code, state.Status, poll.ExpiresAtUtc, state.ClosedAtUtc,
                state.CloseReason, poll.Revision, 0, [], questionType, ResponseCount: responseCount)
            {
                FrontendQuestion = poll.Question
            };
        }

        var countsByNumber = dbContext.Votes.Where(vote => vote.PollId == poll.Id)
            .GroupBy(vote => vote.OptionNumber)
            .Select(votes => new { OptionNumber = votes.Key, VoteCount = votes.LongCount() });

        var counts = await (
            from option in dbContext.PollOptions
            where option.PollId == poll.Id
            join count in countsByNumber on option.OptionNumber equals count.OptionNumber into matchingCounts
            from count in matchingCounts.DefaultIfEmpty()
            orderby option.OptionNumber
            select new PollOptionVoteCount(option.OptionNumber, option.Label, (long?)count!.VoteCount ?? 0L))
            .ToListAsync(cancellationToken);
        var (totalVotes, options) = CalculateTotals(counts);
        var averageRating = poll.QuestionType == PollQuestionType.Rating ? CalculateAverageRating(counts) : null;
        return new PollResultsResponse(poll.Code, state.Status, poll.ExpiresAtUtc, state.ClosedAtUtc,
            state.CloseReason, poll.Revision, totalVotes, options, questionType, averageRating)
        {
            FrontendQuestion = poll.Question
        };
    }

    public static bool IsValidOptionNumber(int optionNumber) => optionNumber is >= 1 and <= PollOption.MaximumCount;

    public static (long TotalVotes, IReadOnlyList<PollOptionResultResponse> Options) CalculateTotals(
        IReadOnlyList<PollOptionVoteCount> counts)
    {
        var totalVotes = counts.Sum(count => count.Votes);
        var options = counts.Select(count => new PollOptionResultResponse(
            count.OptionNumber, count.Label, count.Votes, CalculatePercentage(count.Votes, totalVotes))).ToArray();
        return (totalVotes, options);
    }

    public static decimal CalculatePercentage(long votes, long totalVotes) =>
        totalVotes == 0 ? 0m : Math.Round(votes * 100m / totalVotes, 2, MidpointRounding.AwayFromZero);

    public static decimal? CalculateAverageRating(IReadOnlyList<PollOptionVoteCount> counts)
    {
        var totalVotes = counts.Sum(count => count.Votes);
        if (totalVotes == 0)
        {
            return null;
        }

        var weightedVotes = counts.Sum(count => count.OptionNumber * (decimal)count.Votes);
        return Math.Round(weightedVotes / totalVotes, 2, MidpointRounding.AwayFromZero);
    }

    private Task<long?> FindPollIdAsync(string code, CancellationToken cancellationToken)
    {
        var canonical = PollCodeGenerator.Normalize(code);
        return canonical is null
            ? Task.FromResult<long?>(null)
            : dbContext.Polls.Where(poll => poll.Code == canonical)
                .Select(poll => (long?)poll.Id).SingleOrDefaultAsync(cancellationToken);
    }

    private Task<Poll?> LockPollAsync(long pollId, bool write, CancellationToken cancellationToken) =>
        PollRowLock.Query(dbContext, pollId, write).SingleOrDefaultAsync(cancellationToken);

    private static bool IsUniqueIndexViolation(DbUpdateException exception, string indexName) =>
        exception.InnerException is SqlException sqlException &&
        sqlException.Errors.Cast<SqlError>().Any(error =>
            (error.Number is 2601 or 2627) && error.Message.Contains(indexName, StringComparison.Ordinal));
}

public enum VoteOutcome
{
    Accepted,
    InvalidOption,
    InvalidVoter,
    NotFound,
    Duplicate,
    Closed,
    IncompatibleQuestionType
}

public enum CloseOutcome
{
    Closed,
    MissingCredential,
    InvalidCredential,
    NotFound
}

public readonly record struct PollOptionVoteCount(byte OptionNumber, string Label, long Votes);
