namespace PollSurvey.Api.Contracts.Polls;

public sealed record OpenTextResponsesPage(IReadOnlyList<OpenTextResponseItem> Items, long? NextCursor);

public sealed record OpenTextResponseItem(long Id, string Answer, DateTime SubmittedAtUtc);
