namespace PollSurvey.Api.Contracts.Polls;

public sealed record PollAnalyticsResponse(
    string Code,
    string QuestionType,
    string Status,
    DateTime FromUtc,
    DateTime ToUtc,
    long Revision,
    long TotalVotes,
    IReadOnlyList<PollMinuteVotes> VotesOverTime,
    PollMinuteVotes? PeakVotingMinute,
    PollAnalyticsTopOption? TopOption,
    IReadOnlyList<PollMinuteVotes> TopOptionTrend);

public sealed record PollMinuteVotes(DateTime MinuteUtc, long Votes);

public sealed record PollAnalyticsTopOption(byte OptionNumber, string Label, long Votes);
