using System.Text.Json.Serialization;

namespace PollSurvey.Api.Contracts.Polls;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreatePollRequest
{
    public const string SingleChoice = "singleChoice";

    public string? Question { get; init; }
    public string? QuestionType { get; init; } = SingleChoice;
    public string?[]? Options { get; init; }

    [JsonConverter(typeof(ExpiryTimestampJsonConverter))]
    public DateTimeOffset? ExpiresAtUtc { get; init; }
}
