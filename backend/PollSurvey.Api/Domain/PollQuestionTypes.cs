namespace PollSurvey.Api.Domain;

public static class PollQuestionTypes
{
    private const string SingleChoice = "singleChoice";
    private const string YesNo = "yesNo";
    private const string Rating = "rating";
    private const string OpenText = "openText";

    private static readonly IReadOnlyList<string> YesNoLabels = Array.AsReadOnly<string>(["Yes", "No"]);
    private static readonly IReadOnlyList<string> RatingLabels = Array.AsReadOnly<string>(["1", "2", "3", "4", "5"]);

    public static bool TryParse(string? value, out PollQuestionType questionType)
    {
        questionType = value switch
        {
            SingleChoice => PollQuestionType.SingleChoice,
            YesNo => PollQuestionType.YesNo,
            Rating => PollQuestionType.Rating,
            OpenText => PollQuestionType.OpenText,
            _ => default
        };

        return questionType != default;
    }

    public static string ToApiValue(PollQuestionType questionType) => questionType switch
    {
        PollQuestionType.SingleChoice => SingleChoice,
        PollQuestionType.YesNo => YesNo,
        PollQuestionType.Rating => Rating,
        PollQuestionType.OpenText => OpenText,
        _ => throw new ArgumentOutOfRangeException(nameof(questionType))
    };

    public static IReadOnlyList<string> GetFixedOptionLabels(PollQuestionType questionType) => questionType switch
    {
        PollQuestionType.YesNo => YesNoLabels,
        PollQuestionType.Rating => RatingLabels,
        PollQuestionType.OpenText => [],
        _ => throw new ArgumentOutOfRangeException(nameof(questionType), "This question type does not have fixed options.")
    };

    public static int GetMaximumOptionNumber(PollQuestionType questionType) => questionType == PollQuestionType.SingleChoice
        ? PollOption.MaximumCount
        : GetFixedOptionLabels(questionType).Count;
}
