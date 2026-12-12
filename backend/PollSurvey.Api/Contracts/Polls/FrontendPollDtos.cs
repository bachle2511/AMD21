using System.Text.Json.Serialization;
using PollSurvey.Api.Contracts.Polls;

namespace PollSurvey.Api.Contracts.Polls;

public sealed class FrontendCreatePollRequest
{
    public string? Question { get; init; }
    public string? QuestionType { get; init; } = "MultipleChoice";
    public string?[]? Options { get; init; }
    // Optional https image link per option (MultipleChoice: one per option; YesNo: [yes, no]).
    public string?[]? OptionImages { get; init; }
    public int? ExpiresInMinutes { get; init; }
    public bool AllowQa { get; init; }

    // Kept as a compatibility input for clients that already use the Phase 9
    // compatibility endpoint. PollPulse itself sends expiresInMinutes.
    [JsonConverter(typeof(ExpiryTimestampJsonConverter))]
    public DateTimeOffset? ExpiresAtUtc { get; init; }
}

public sealed class FrontendVoteRequest
{
    [JsonNumberHandling(JsonNumberHandling.Strict)]
    public int? OptionIndex { get; init; }
    public string? TextResponse { get; init; }
    public string? VoterToken { get; init; }
}

public sealed class FrontendClosePollRequest
{
    public string? CreatorSecret { get; init; }
}

public sealed record FrontendPollCreated(
    string Code,
    string CreatorSecret,
    string SharePath,
    string Question);

// PollPulse React renders each option directly ({option}), so options are plain
// strings ordered by index: ["Alpha", "Beta"]. Index i in this array is the
// optionIndex the client sends back when voting.
public sealed record FrontendPollDetail(
    string Code,
    string Question,
    string Status,
    IReadOnlyList<string> Options,
    string QuestionType,
    DateTime? ExpiresAt,
    DateTime? ClosedAtUtc,
    string? CloseReason,
    bool IsExpired,
    long TotalVotes,
    // Same order as Options; null entry = no image for that option.
    IReadOnlyList<string?>? OptionImages = null);

public sealed record FrontendOptionResult(int Index, string Label, long Count, decimal Percentage);

public sealed record FrontendTextResponse(string Text, DateTime VotedAt);

public sealed record FrontendAnalytics(
    IReadOnlyList<FrontendTimelinePoint> Timeline,
    FrontendPeakVotingMinute? PeakVotingMinute,
    FrontendTopOption? TopOptionTrend,
    IReadOnlyList<FrontendTimelinePoint> TopOptionTimeline)
{
    public static FrontendAnalytics From(PollAnalyticsResponse analytics)
    {
        var topOption = analytics.TopOption is null || analytics.TotalVotes == 0
            ? null
            : new FrontendTopOption(
                analytics.TopOption.Label,
                Math.Round(analytics.TopOption.Votes * 100m / analytics.TotalVotes, 2, MidpointRounding.AwayFromZero));

        return new FrontendAnalytics(
            analytics.VotesOverTime.Select(point =>
                new FrontendTimelinePoint(point.MinuteUtc, point.Votes)).ToArray(),
            analytics.PeakVotingMinute is null
                ? null
                : new FrontendPeakVotingMinute(
                    analytics.PeakVotingMinute.MinuteUtc, analytics.PeakVotingMinute.Votes),
            topOption,
            // Votes per minute for the leading option (Distinction: "top option trend").
            analytics.TopOptionTrend.Select(point =>
                new FrontendTimelinePoint(point.MinuteUtc, point.Votes)).ToArray());
    }
}

public sealed record FrontendTimelinePoint(DateTime MinuteUtc, long Votes);
public sealed record FrontendPeakVotingMinute(DateTime MinuteUtc, long Votes);
public sealed record FrontendTopOption(string Label, decimal Percentage);

public sealed record FrontendPollResults(
    string Code,
    string Question,
    string Status,
    long TotalVotes,
    string QuestionType,
    DateTime? ExpiresAt,
    DateTime? ClosedAtUtc,
    string? CloseReason,
    long Revision,
    decimal? AverageRating,
    bool IsExpired,
    IReadOnlyList<FrontendOptionResult> OptionResults,
    IReadOnlyList<FrontendTextResponse> TextResponses,
    FrontendAnalytics? Analytics,
    bool AllowQa,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ResponseCount)
{
    public static FrontendPollResults FromSnapshot(
        PollResultsResponse snapshot,
        string question,
        bool isCreator = false,
        IReadOnlyList<FrontendTextResponse>? textResponses = null,
        FrontendAnalytics? analytics = null)
    {
        var isExpired = string.Equals(snapshot.CloseReason, "expired", StringComparison.Ordinal);
        return new FrontendPollResults(
            snapshot.Code,
            question,
            ToFrontendStatus(snapshot.Status),
            snapshot.QuestionType == "openText" ? snapshot.ResponseCount ?? 0L : snapshot.TotalVotes,
            ToFrontendQuestionType(snapshot.QuestionType),
            snapshot.ExpiresAtUtc,
            snapshot.ClosedAtUtc,
            snapshot.CloseReason,
            snapshot.Revision,
            snapshot.AverageRating,
            isExpired,
            snapshot.Options.Select(option => new FrontendOptionResult(
                option.OptionNumber - 1, option.Label, option.Votes, option.Percentage)).ToArray(),
            isCreator ? (textResponses ?? Array.Empty<FrontendTextResponse>()) : Array.Empty<FrontendTextResponse>(),
            isCreator ? analytics : null,
            false, // Q&A is intentionally disabled until its persistence and anti-abuse rules are agreed.
            snapshot.ResponseCount);
    }

    internal static string ToFrontendStatus(string status) =>
        status == "closed" ? "Closed" : "Open";

    private static string ToFrontendQuestionType(string questionType) => questionType switch
    {
        "singleChoice" => "MultipleChoice",
        "yesNo" => "YesNo",
        "rating" => "Rating",
        "openText" => "OpenText",
        _ => questionType
    };
}

public sealed record FrontendPollError(string Error);
