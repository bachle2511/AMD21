namespace PollSurvey.Api.Domain;

public sealed class PollOption
{
    public const int LabelMaxLength = 100;
    public const int MaximumCount = 6;
    public const int ImageUrlMaxLength = 2048;

    public long PollId { get; set; }
    public byte OptionNumber { get; init; }
    public required string Label { get; init; }
    public string? ImageUrl { get; init; }
    public Poll Poll { get; set; } = null!;
}
