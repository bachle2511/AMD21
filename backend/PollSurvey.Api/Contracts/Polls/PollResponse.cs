namespace PollSurvey.Api.Contracts.Polls;

public sealed record PollResponse(
    string Code,
    string ShareUrl,
    string Question,
    string QuestionType,
    IReadOnlyList<PollOptionResponse> Options,
    string Status,
    DateTime? ExpiresAtUtc,
    DateTime? ClosedAtUtc,
    string? CloseReason);

public sealed record PollOptionResponse(byte OptionNumber, string Label);
