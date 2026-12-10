using System.Text.Json.Serialization;

namespace PollSurvey.Api.Contracts.Polls;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class SubmitVoteRequest
{
    public int OptionNumber { get; init; }
}
