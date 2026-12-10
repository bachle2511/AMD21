namespace PollSurvey.Api.Domain;

public sealed class Vote
{
    public long Id { get; set; }
    public long PollId { get; init; }
    public byte OptionNumber { get; init; }
    public required byte[] VoterHash { get; init; }
    public DateTime VotedAtUtc { get; init; }
    public PollOption Option { get; set; } = null!;
}
