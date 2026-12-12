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

            ValidateOptionImages(request.OptionImageUrls,
                questionType == PollQuestionType.YesNo ? PollQuestionTypes.GetFixedOptionLabels(questionType).Count : 0,
                errors);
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

        ValidateOptionImages(request.OptionImageUrls, request.Options.Length, errors);
        return errors;
    }

    // Image links are optional. When sent, there must be exactly one entry per option
    // (null or empty = no image) and every link must be an absolute https URL.
    private static void ValidateOptionImages(string?[]? imageUrls, int optionCount, Dictionary<string, string[]> errors)
    {
        if (imageUrls is null)
        {
            return;
        }

        if (optionCount == 0)
        {
            errors["optionImageUrls"] = ["Image links are only supported for singleChoice and yesNo polls."];
            return;
        }

        if (imageUrls.Length != optionCount)
        {
            errors["optionImageUrls"] = ["Provide one image link (or null) for each option."];
            return;
        }

        foreach (var imageUrl in imageUrls)
        {
            if (!string.IsNullOrWhiteSpace(imageUrl) && !IsAllowedImageUrl(imageUrl.Trim()))
            {
                errors["optionImageUrls"] =
                    [$"Images must be uploaded images or absolute https URLs of at most {PollOption.ImageUrlMaxLength} characters."];
                return;
            }
        }
    }

    // Accepts an image uploaded to this API (/api/polls/images/{guid}) or an external https link.
    internal static bool IsAllowedImageUrl(string value) =>
        value.Length <= PollOption.ImageUrlMaxLength &&
        (IsUploadedImagePath(value) ||
         (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps));

    internal static bool IsUploadedImagePath(string value) =>
        value.StartsWith(UploadedImage.PathPrefix, StringComparison.Ordinal) &&
        Guid.TryParseExact(value[UploadedImage.PathPrefix.Length..], "D", out _);

    internal static string? NormalizeImageUrl(string?[]? imageUrls, int index) =>
        imageUrls is not null && index < imageUrls.Length && !string.IsNullOrWhiteSpace(imageUrls[index])
            ? imageUrls[index]!.Trim()
            : null;

    internal static DateTime? NormalizeExpiryUtc(DateTimeOffset? expiry) => expiry is DateTimeOffset timestamp
        ? PollLifecycle.TruncateToMilliseconds(timestamp.UtcDateTime)
        : null;
}
