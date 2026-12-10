namespace PollSurvey.Api.Contracts.Polls;

public sealed record VoteResponse(bool Accepted, DateTime VotedAtUtc);
