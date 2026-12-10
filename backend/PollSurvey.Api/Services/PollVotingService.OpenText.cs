using Microsoft.EntityFrameworkCore;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Domain;
using PollSurvey.Api.Security;

namespace PollSurvey.Api.Services;

public sealed partial class PollVotingService
{
    private const int MaxAnswerLength = 1000;
    private const int MaxResponsePageSize = 100;
    private const string OpenTextVoterIndexName = "UX_OpenTextResponses_PollId_VoterHash";

    public async Task<OpenTextSubmitOutcome> SubmitOpenTextResponseAsync(
        string code,
        string? answer,
        byte[]? voterHash,
        CancellationToken cancellationToken)
    {
        var normalizedAnswer = NormalizeOpenTextAnswer(answer);
        if (normalizedAnswer is null)
        {
            return OpenTextSubmitOutcome.InvalidAnswer;
        }

        var pollId = await FindPollIdAsync(code, cancellationToken);
        if (pollId is null)
        {
            return OpenTextSubmitOutcome.NotFound;
        }

        if (voterHash is not { Length: 32 })
        {
            return OpenTextSubmitOutcome.InvalidVoter;
        }

        PollResultsResponse snapshot;
        await using (var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken))
        {
            var poll = await LockPollAsync(pollId.Value, write: true, cancellationToken);
            if (poll is null)
            {
                return OpenTextSubmitOutcome.NotFound;
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            if (PollLifecycle.Evaluate(poll.ExpiresAtUtc, poll.ClosedAtUtc, now).IsClosed)
            {
                return OpenTextSubmitOutcome.Closed;
            }

            if (poll.QuestionType != PollQuestionType.OpenText)
            {
                return OpenTextSubmitOutcome.IncompatibleQuestionType;
            }

            var hasResponded = await dbContext.OpenTextResponses.AnyAsync(
                response => response.PollId == poll.Id && response.VoterHash == voterHash, cancellationToken);
            if (hasResponded)
            {
                return OpenTextSubmitOutcome.Duplicate;
            }

            var response = new OpenTextResponse
            {
                PollId = poll.Id,
                VoterHash = voterHash,
                Answer = normalizedAnswer,
                SubmittedAtUtc = PollLifecycle.TruncateToMilliseconds(now)
            };
            dbContext.OpenTextResponses.Add(response);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (IsUniqueIndexViolation(exception, OpenTextVoterIndexName))
            {
                return OpenTextSubmitOutcome.Duplicate;
            }
            finally
            {
                dbContext.Entry(response).State = EntityState.Detached;
            }

            await IncrementRevisionAsync(poll, cancellationToken);
            snapshot = await ReadResultsSnapshotAsync(poll, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await notifier.PublishAsync(snapshot);
        return OpenTextSubmitOutcome.Accepted;
    }

    public async Task<(OpenTextReadOutcome Outcome, OpenTextResponsesPage? Page)> GetOpenTextResponsesAsync(
        string code,
        string? creatorCredential,
        int limit,
        long? after,
        CancellationToken cancellationToken)
    {
        if (limit is < 1 or > MaxResponsePageSize || after is <= 0)
        {
            return (OpenTextReadOutcome.InvalidPagination, null);
        }

        var canonical = PollCodeGenerator.Normalize(code);
        if (canonical is null)
        {
            return (OpenTextReadOutcome.NotFound, null);
        }

        var poll = await dbContext.Polls.Where(poll => poll.Code == canonical)
            .Select(poll => new { poll.Id, poll.QuestionType, poll.OwnerHash })
            .SingleOrDefaultAsync(cancellationToken);
        if (poll is null)
        {
            return (OpenTextReadOutcome.NotFound, null);
        }

        if (string.IsNullOrEmpty(creatorCredential))
        {
            return (OpenTextReadOutcome.MissingCredential, null);
        }

        if (!PollCreatorCredential.Matches(creatorCredential, poll.OwnerHash))
        {
            return (OpenTextReadOutcome.InvalidCredential, null);
        }

        if (poll.QuestionType != PollQuestionType.OpenText)
        {
            return (OpenTextReadOutcome.IncompatibleQuestionType, null);
        }

        var afterId = after ?? 0;
        var items = await dbContext.OpenTextResponses
            .Where(response => response.PollId == poll.Id && response.Id > afterId)
            .OrderBy(response => response.Id)
            .Select(response => new OpenTextResponseItem(response.Id, response.Answer, response.SubmittedAtUtc))
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        long? nextCursor = null;
        if (items.Count > limit)
        {
            items.RemoveAt(limit);
            nextCursor = items[^1].Id;
        }

        return (OpenTextReadOutcome.Found, new OpenTextResponsesPage(items, nextCursor));
    }

    public static string? NormalizeOpenTextAnswer(string? answer)
    {
        var normalized = answer?.Trim();
        return normalized is { Length: >= 1 and <= MaxAnswerLength } ? normalized : null;
    }
}

public enum OpenTextSubmitOutcome
{
    Accepted,
    InvalidAnswer,
    InvalidVoter,
    NotFound,
    Duplicate,
    Closed,
    IncompatibleQuestionType
}

public enum OpenTextReadOutcome
{
    Found,
    MissingCredential,
    InvalidCredential,
    NotFound,
    IncompatibleQuestionType,
    InvalidPagination
}
