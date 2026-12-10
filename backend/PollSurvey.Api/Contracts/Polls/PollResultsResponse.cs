using System.Text.Json.Serialization;

namespace PollSurvey.Api.Contracts.Polls;

public sealed record PollResultsResponse(
    string Code,
    string Status,
    DateTime? ExpiresAtUtc,
    DateTime? ClosedAtUtc,
    string? CloseReason,
    long Revision,
    long TotalVotes,
    IReadOnlyList<PollOptionResultResponse> Options,
    string QuestionType = "singleChoice",
    decimal? AverageRating = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ResponseCount = null)
{
    [JsonIgnore]
    internal string? FrontendQuestion { get; init; }
}

public sealed record PollOptionResultResponse(byte OptionNumber, string Label, long Votes, decimal Percentage);
