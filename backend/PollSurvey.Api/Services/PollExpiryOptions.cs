namespace PollSurvey.Api.Services;

public sealed class PollExpiryOptions
{
    public const string SectionName = "PollExpiry";

    public bool Enabled { get; set; } = true;
    public int IntervalSeconds { get; set; } = 5;
}
