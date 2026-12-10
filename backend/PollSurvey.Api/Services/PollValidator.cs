using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Domain;

namespace PollSurvey.Api.Services;

public static class PollValidator
{
    public static Dictionary<string, string[]> Validate(CreatePollRequest request) =>
        Validate(request, TimeProvider.System.GetUtcNow().UtcDateTime);

    public static Dictionary<string, string[]> Validate(CreatePollRequest request, DateTime utcNow)
    {
        var errors = new Dictionary<string, string[]>();

        var questionLength = request.Question?.Trim().Length ?? 0;
        if (questionLength is < 1 or > Poll.QuestionMaxLength)
        {
            errors["question"] = [$"The question must contain 1 to {Poll.QuestionMaxLength} characters."];
        }

        var recognizedQuestionType = PollQuestionTypes.TryParse(request.QuestionType, out var questionType);
        if (!recognizedQuestionType)
        {
            errors["questionType"] = ["Choose singleChoice, yesNo, rating, or openText."];
        }

        if (NormalizeExpiryUtc(request.ExpiresAtUtc) is DateTime expiry && expiry <= utcNow)
        {
            errors["expiresAtUtc"] = ["The expiry time must be in the future."];
        }

        if (!recognizedQuestionType)
        {
            return errors;
        }

        if (questionType != PollQuestionType.SingleChoice)
        {
            if (request.Options is not null)
            {
                errors["options"] = ["Options may only be provided for singleChoice polls."];
            }

            return errors;
        }

        if (request.Options is not { Length: >= 2 and <= PollOption.MaximumCount })
        {
            errors["options"] = [$"Provide between 2 and {PollOption.MaximumCount} options."];
            return errors;
        }

        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var option in request.Options)
        {
            var label = option?.Trim();
            if (string.IsNullOrEmpty(label) || label.Length > PollOption.LabelMaxLength)
            {
                errors["options"] = [$"Each option must contain 1 to {PollOption.LabelMaxLength} characters."];
                break;
            }

            if (!labels.Add(label))
            {
                errors["options"] = ["Options must be distinct after trimming and ignoring case."];
                break;
            }
        }

        return errors;
    }

    internal static DateTime? NormalizeExpiryUtc(DateTimeOffset? expiry) => expiry is DateTimeOffset timestamp
        ? PollLifecycle.TruncateToMilliseconds(timestamp.UtcDateTime)
        : null;
}
