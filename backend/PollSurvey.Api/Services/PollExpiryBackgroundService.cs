using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PollSurvey.Api.Data;
using PollSurvey.Api.Domain;

namespace PollSurvey.Api.Services;

public sealed class PollExpiryBackgroundService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IOptions<PollExpiryOptions> options,
    ILogger<PollExpiryBackgroundService> logger) : BackgroundService
{
    private const int BatchSize = 32;

    public async Task<int> ProcessDuePollsAsync(CancellationToken cancellationToken)
    {
        var pollIds = await FindDuePollIdsAsync(cancellationToken);
        var finalized = 0;
        foreach (var pollId in pollIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var voting = scope.ServiceProvider.GetRequiredService<PollVotingService>();
                if (await voting.FinalizeExpiryAsync(pollId, cancellationToken))
                {
                    finalized++;
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("Poll expiry failed for poll ID {PollId} ({FailureType})", pollId, exception.GetType().Name);
            }
        }

        return finalized;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        var interval = TimeSpan.FromSeconds(options.Value.IntervalSeconds);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ProcessDuePollsAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning("Poll expiry scan failed ({FailureType})", exception.GetType().Name);
                }

                await Task.Delay(interval, timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown can interrupt a database operation or the wait for the next scan.
        }
    }

    private async Task<List<long>> FindDuePollIdsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PollSurveyDbContext>();
        var now = PollLifecycle.TruncateToMilliseconds(timeProvider.GetUtcNow().UtcDateTime);
        return await dbContext.Polls
            .Where(poll => poll.ClosedAtUtc == null && poll.ExpiresAtUtc != null && poll.ExpiresAtUtc <= now)
            .OrderBy(poll => poll.ExpiresAtUtc)
            .ThenBy(poll => poll.Id)
            .Select(poll => poll.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);
    }
}
