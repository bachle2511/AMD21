namespace PollSurvey.Api.Domain;

public sealed class Poll
{
    public const int CodeLength = 8;
    public const string CodeAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    public const int QuestionMaxLength = 300;

    public long Id { get; set; }
    public required string Code { get; init; }
    public required string Question { get; init; }
    public PollQuestionType QuestionType { get; init; }
    public required byte[] OwnerHash { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime? ExpiresAtUtc { get; set; }
    public DateTime? ClosedAtUtc { get; set; }
    public long Revision { get; set; }
    public List<PollOption> Options { get; init; } = [];
}
