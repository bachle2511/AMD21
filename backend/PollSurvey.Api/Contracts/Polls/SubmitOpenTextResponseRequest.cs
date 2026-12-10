using System.Text.Json.Serialization;

namespace PollSurvey.Api.Contracts.Polls;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class SubmitOpenTextResponseRequest
{
    public string? Answer { get; init; }
}
