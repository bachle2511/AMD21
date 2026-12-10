namespace PollSurvey.Api.Domain;

public sealed class OpenTextResponse
{
    public long Id { get; set; }
    public long PollId { get; init; }
    public required byte[] VoterHash { get; init; }
    public required string Answer { get; init; }
    public DateTime SubmittedAtUtc { get; init; }
    public Poll Poll { get; set; } = null!;
}
