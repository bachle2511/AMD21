using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Data;
using PollSurvey.Api.Domain;
using PollSurvey.Api.Security;

namespace PollSurvey.Api.Services;

public sealed class PollService(PollSurveyDbContext dbContext, TimeProvider timeProvider, IConfiguration configuration)
{
    private const int MaxCodeAttempts = 4;
    private readonly string _frontendBaseUrl = ReadFrontendBaseUrl(configuration);

    public async Task<(PollResponse Poll, string CreatorCredential)> CreateAsync(
        CreatePollRequest request,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        if (!PollQuestionTypes.TryParse(request.QuestionType, out var questionType))
        {
            throw new ArgumentException("A valid question type is required to create a poll.", nameof(request));
        }

        var creator = PollCreatorCredential.Generate();
        var createdAtUtc = PollLifecycle.TruncateToMilliseconds(utcNow);
        var expiresAtUtc = PollValidator.NormalizeExpiryUtc(request.ExpiresAtUtc);
        var question = request.Question!.Trim();
        var labels = questionType == PollQuestionType.SingleChoice
            ? request.Options!.Select(option => option!.Trim()).ToArray()
            : PollQuestionTypes.GetFixedOptionLabels(questionType);

        for (var attempt = 1; ; attempt++)
        {
            var poll = new Poll
            {
                Code = PollCodeGenerator.Generate(),
                Question = question,
                QuestionType = questionType,
                OwnerHash = creator.Hash,
                CreatedAtUtc = createdAtUtc,
                ExpiresAtUtc = expiresAtUtc,
                Options = labels.Select((label, index) => new PollOption
                {
                    OptionNumber = (byte)(index + 1),
                    Label = label,
                    ImageUrl = PollValidator.NormalizeImageUrl(request.OptionImageUrls, index)
                }).ToList()
            };

            dbContext.Polls.Add(poll);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return (ToResponse(poll), creator.Value);
            }
            catch (DbUpdateException exception) when (attempt < MaxCodeAttempts && IsCodeCollision(exception))
            {
                // A new graph is required after the failed insert rolls back.
                foreach (var option in poll.Options.ToArray())
                {
                    dbContext.Entry(option).State = EntityState.Detached;
                }

                dbContext.Entry(poll).State = EntityState.Detached;
            }
        }
    }

    public async Task<PollResponse?> GetByCodeAsync(string code, CancellationToken cancellationToken)
    {
        var canonical = PollCodeGenerator.Normalize(code);
        if (canonical is null)
        {
            return null;
        }

        var poll = await dbContext.Polls
            .AsNoTracking()
            .Include(poll => poll.Options)
            .SingleOrDefaultAsync(poll => poll.Code == canonical, cancellationToken);

        return poll is null ? null : ToResponse(poll);
    }

    private PollResponse ToResponse(Poll poll)
    {
        var state = PollLifecycle.Evaluate(poll.ExpiresAtUtc, poll.ClosedAtUtc, timeProvider.GetUtcNow().UtcDateTime);
        return new PollResponse(
            poll.Code,
            $"{_frontendBaseUrl}/poll/{poll.Code}",
            poll.Question,
            PollQuestionTypes.ToApiValue(poll.QuestionType),
            poll.Options.OrderBy(option => option.OptionNumber)
                .Select(option => new PollOptionResponse(option.OptionNumber, option.Label, option.ImageUrl))
                .ToArray(),
            state.Status,
            poll.ExpiresAtUtc,
            state.ClosedAtUtc,
            state.CloseReason);
    }

    private static bool IsCodeCollision(DbUpdateException exception) =>
        exception.InnerException is SqlException sqlException &&
        sqlException.Errors.Cast<SqlError>().Any(error =>
            (error.Number is 2601 or 2627) &&
            error.Message.Contains(PollSurveyDbContext.PollCodeIndexName, StringComparison.Ordinal));

    private static string ReadFrontendBaseUrl(IConfiguration configuration)
    {
        var value = configuration["PublicUrls:FrontendBaseUrl"];
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            throw new InvalidOperationException("PublicUrls:FrontendBaseUrl must be an absolute HTTP or HTTPS base URL.");
        }

        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }
}
