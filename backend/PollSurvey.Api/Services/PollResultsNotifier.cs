using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Data;
using PollSurvey.Api.Hubs;
using PollSurvey.Api.Security;

namespace PollSurvey.Api.Services;

public sealed class PollResultsNotifier
{
    private readonly IHubContext<PollResultsHub> hub;
    private readonly PollSurveyDbContext? dbContext;
    private readonly PollAnalyticsService? analytics;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<PollResultsNotifier> logger;

    public PollResultsNotifier(IHubContext<PollResultsHub> hub, ILogger<PollResultsNotifier> logger)
        : this(hub, null, null, TimeProvider.System, logger)
    {
    }

    public PollResultsNotifier(
        IHubContext<PollResultsHub> hub,
        PollSurveyDbContext? dbContext,
        PollAnalyticsService? analytics,
        TimeProvider timeProvider,
        ILogger<PollResultsNotifier> logger)
    {
        this.hub = hub;
        this.dbContext = dbContext;
        this.analytics = analytics;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(2);

    public async Task PublishAsync(PollResultsResponse snapshot, bool pollClosed = false)
    {
        var code = PollCodeGenerator.Normalize(snapshot.Code);
        if (code is null)
        {
            logger.LogWarning("Skipped poll results notification for an invalid code at revision {Revision}", snapshot.Revision);
            return;
        }

        using var timeout = new CancellationTokenSource(PublishTimeout);
        Task? sending = null;
        try
        {
            var sends = new List<Task>
            {
                hub.Clients.Group(PollResultsHub.GroupName(code))
                    .SendAsync(PollResultsHub.ResultsUpdated, snapshot, timeout.Token)
            };

            if (snapshot.FrontendQuestion is { } question)
            {
                var publicFrontend = FrontendPollResults.FromSnapshot(snapshot, question);
                var eventName = pollClosed ? PollResultsHub.PollClosed : PollResultsHub.ResultsUpdated;
                sends.Add(hub.Clients.Group(PollResultsHub.FrontendGroupName(code))
                    .SendAsync(eventName, publicFrontend, timeout.Token));

                var creatorFrontend = await CreateCreatorSnapshotAsync(snapshot, question, timeout.Token);
                if (creatorFrontend is not null)
                {
                    sends.Add(hub.Clients.Group(PollResultsHub.FrontendCreatorGroupName(code))
                        .SendAsync(eventName, creatorFrontend, timeout.Token));
                }
            }

            sending = Task.WhenAll(sends);
            await sending.WaitAsync(timeout.Token);
        }
        catch (Exception exception)
        {
            if (sending is not null)
            {
                _ = ObserveCompletionAsync(sending);
            }

            logger.LogWarning("Poll results notification failed for {PollCode} at revision {Revision} ({FailureType})",
                code, snapshot.Revision, exception.GetType().Name);
        }
    }

    private async Task<FrontendPollResults?> CreateCreatorSnapshotAsync(
        PollResultsResponse snapshot, string question, CancellationToken cancellationToken)
    {
        if (dbContext is null || analytics is null)
        {
            return null;
        }

        IReadOnlyList<FrontendTextResponse> textResponses = [];
        FrontendAnalytics? frontendAnalytics = null;

        if (snapshot.QuestionType == "openText")
        {
            var pollId = await dbContext.Polls.Where(poll => poll.Code == snapshot.Code)
                .Select(poll => (long?)poll.Id).SingleOrDefaultAsync(cancellationToken);
            if (pollId is null)
            {
                return null;
            }

            var items = await dbContext.OpenTextResponses
                .Where(response => response.PollId == pollId.Value)
                .OrderByDescending(response => response.Id)
                .Take(100)
                .OrderBy(response => response.Id)
                .Select(response => new FrontendTextResponse(response.Answer, response.SubmittedAtUtc))
                .ToListAsync(cancellationToken);
            textResponses = items;
        }
        else
        {
            var now = timeProvider.GetUtcNow();
            if (AnalyticsTimeRange.TryCreate(null, null, now, out var range))
            {
                var analyticsSnapshot = await analytics.GetAnalyticsForNotifierAsync(
                    snapshot.Code, range, cancellationToken);
                if (analyticsSnapshot is not null)
                {
                    frontendAnalytics = FrontendAnalytics.From(analyticsSnapshot);
                }
            }
        }

        return FrontendPollResults.FromSnapshot(
            snapshot, question, isCreator: true,
            textResponses: textResponses, analytics: frontendAnalytics);
    }

    private static async Task ObserveCompletionAsync(Task sending)
    {
        try
        {
            await sending;
        }
        catch (Exception)
        {
            // The publish failure or timeout was already reported.
        }
    }
}
