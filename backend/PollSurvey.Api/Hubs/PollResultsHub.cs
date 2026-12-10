using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PollSurvey.Api.Data;
using PollSurvey.Api.Security;

namespace PollSurvey.Api.Hubs;

public sealed class PollResultsHub(PollSurveyDbContext dbContext) : Hub
{
    public const string Route = "/hubs/poll";
    public const string LegacyRoute = "/hubs/polls";
    public const string ResultsUpdated = "ResultsUpdated";
    internal const string PollClosed = "PollClosed";

    public async Task JoinPoll(string? code)
    {
        var canonical = NormalizeCode(code);
        var cancellationToken = Context.ConnectionAborted;
        var poll = await dbContext.Polls
            .Where(row => row.Code == canonical)
            .Select(row => new { row.OwnerHash })
            .SingleOrDefaultAsync(cancellationToken);
        if (poll is null)
        {
            throw new HubException("poll_not_found");
        }

        var creatorCookieName = $"{PollCreatorCredential.CookieName}-{canonical}";
        var creatorSecret = Context.GetHttpContext()?.Request.Cookies[creatorCookieName];
        var group = PollCreatorCredential.Matches(creatorSecret, poll.OwnerHash)
            ? FrontendCreatorGroupName(canonical)
            : ConnectionGroupName(canonical);
        await Groups.AddToGroupAsync(Context.ConnectionId, group, cancellationToken);
    }

    public async Task LeavePoll(string? code)
    {
        var canonical = NormalizeCode(code);
        await Groups.RemoveFromGroupAsync(
            Context.ConnectionId, ConnectionGroupName(canonical), Context.ConnectionAborted);
        await Groups.RemoveFromGroupAsync(
            Context.ConnectionId, FrontendCreatorGroupName(canonical), Context.ConnectionAborted);
    }

    internal static string GroupName(string canonicalCode) => $"poll:{canonicalCode}";
    internal static string FrontendGroupName(string canonicalCode) => $"frontend-poll:{canonicalCode}";
    internal static string FrontendCreatorGroupName(string canonicalCode) => $"frontend-poll-creator:{canonicalCode}";

    private string ConnectionGroupName(string canonicalCode) =>
        Context.GetHttpContext() is { } context && FrontendCompatibility.IsCompatibilityRequest(context)
            ? FrontendGroupName(canonicalCode)
            : GroupName(canonicalCode);

    private static string NormalizeCode(string? code) =>
        PollCodeGenerator.Normalize(code) ?? throw new HubException("invalid_poll_code");
}
