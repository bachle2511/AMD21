using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Services;
using Xunit;
using static PollSurvey.IntegrationTests.PollSignalRTestClient;

namespace PollSurvey.IntegrationTests;

public sealed class PollExpiryTests : IClassFixture<PollExpiryApiFactory>
{
    private static readonly TimeSpan RecheckLimit = TimeSpan.FromSeconds(10);
    private static readonly string[] ChoiceLabels = ["Friday", "Saturday"];
    private static DateTimeOffset StartUtc => PollExpiryApiFactory.InitialUtc;
    private static DateTimeOffset ExpiryUtc => StartUtc.AddMinutes(1);
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;
    private readonly PollExpiryApiFactory _factory;

    public PollExpiryTests(PollExpiryApiFactory factory)
    {
        _factory = factory;
        _factory.Clock.SetUtcNow(StartUtc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OmittedOrNullExpiryCreatesAPollThatStaysOpen(bool sendNullExpiry)
    {
        using var creator = _factory.NewSession();
        var poll = await CreatePollAsync(creator, sendExpiry: sendNullExpiry);
        Assert.Null(poll.ExpiresAtUtc);
        _factory.Clock.SetUtcNow(ExpiryUtc.AddDays(30));

        await RunExpiryPassAsync(_factory);

        var result = await GetResultsAsync(creator, poll.Code);
        Assert.Equal("open", result.Status);
        Assert.Null(result.ExpiresAtUtc);
        Assert.Null(result.ClosedAtUtc);
        Assert.Null(result.CloseReason);
        Assert.Equal(0, result.Revision);
        var stored = await ReadStoredPollAsync(_factory, poll.Code);
        Assert.Null(stored.ExpiresAtUtc);
        Assert.Null(stored.ClosedAtUtc);
        Assert.Equal(0, stored.Revision);
    }

    [Fact]
    public async Task FutureExpiryWithOffsetIsStoredAndReturnedAsUtcToMillisecondPrecision()
    {
        using var creator = _factory.NewSession();
        var poll = await CreatePollAsync(creator, "2030-01-01T07:01:00.1234567+07:00", sendExpiry: true);
        var expected = ExpiryUtc.AddMilliseconds(123).UtcDateTime;

        Assert.Equal(expected, poll.ExpiresAtUtc);
        Assert.Equal(DateTimeKind.Utc, poll.ExpiresAtUtc?.Kind);
        Assert.Equal("open", poll.Status);
        var stored = await ReadStoredPollAsync(_factory, poll.Code);
        Assert.Equal(expected, stored.ExpiresAtUtc);
        Assert.Equal(DateTimeKind.Utc, stored.ExpiresAtUtc?.Kind);
        Assert.Null(stored.ClosedAtUtc);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task RejectsExpiryThatIsNotInTheFuture(int millisecondsFromNow)
    {
        using var creator = _factory.NewSession();
        var expiry = StartUtc.AddMilliseconds(millisecondsFromNow);

        using var response = await PostPollAsync(creator, expiry.ToString("O"), sendExpiry: true);

        await AssertInvalidExpiryAsync(response);
    }

    [Theory]
    [InlineData("2030-01-01T00:01:00")]
    [InlineData("later")]
    public async Task RejectsTimestampsWithoutAValidExplicitTimezone(string expiry)
    {
        using var creator = _factory.NewSession();
        using var response = await PostPollAsync(creator, expiry, sendExpiry: true);
        await AssertInvalidExpiryAsync(response);
    }

    [Theory]
    [InlineData(-1, HttpStatusCode.OK)]
    [InlineData(0, HttpStatusCode.Conflict)]
    [InlineData(1, HttpStatusCode.Conflict)]
    public async Task EnforcesTheExactExpiryBoundaryWithoutABackgroundPass(int offsetMilliseconds, HttpStatusCode expected)
    {
        using var creator = _factory.NewSession();
        var poll = await CreateExpiringPollAsync(creator);
        using var voter = _factory.NewSession();
        await ReadPollAsync(voter, poll.Code);
        var voteAt = ExpiryUtc.AddMilliseconds(offsetMilliseconds);
        _factory.Clock.SetUtcNow(voteAt);

        using var response = await VoteAsync(voter, poll.Code);

        Assert.Equal(expected, response.StatusCode);
        var stored = await ReadStoredPollAsync(_factory, poll.Code);
        Assert.Null(stored.ClosedAtUtc);
        if (expected == HttpStatusCode.OK)
        {
            var receipt = await response.Content.ReadFromJsonAsync<VoteResponse>(cancellationToken: CancellationToken);
            Assert.Equal(voteAt.UtcDateTime, Assert.IsType<VoteResponse>(receipt).VotedAtUtc);
            Assert.Equal(1, stored.TotalVotes);
            Assert.Equal(1, stored.Revision);
            Assert.Equal("open", (await GetResultsAsync(voter, poll.Code)).Status);
        }
        else
        {
            await AssertProblemCodeAsync(response, "poll_closed");
            AssertExpired(await GetResultsAsync(voter, poll.Code), revision: 0, totalVotes: 0);
            Assert.Equal(0, stored.Revision);
            Assert.Equal(0, stored.TotalVotes);
        }
    }

    [Fact]
    public async Task ManualClosureBeforeExpiryPreservesItsTimeReasonAndRecordedVotes()
    {
        using var creator = _factory.NewSession();
        var poll = await CreateExpiringPollAsync(creator);
        using var voter = _factory.NewSession();
        await ReadPollAsync(voter, poll.Code);
        await AcceptVoteAsync(voter, poll.Code);
        var manualTime = ExpiryUtc.AddMilliseconds(-1);
        _factory.Clock.SetUtcNow(manualTime);
        using var closed = await CloseAsync(creator, poll.Code);
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);

        _factory.Clock.SetUtcNow(ExpiryUtc.AddMinutes(10));
        Assert.False(await FinalizeAsync((await ReadStoredPollAsync(_factory, poll.Code)).Id));
        await RunExpiryPassAsync(_factory);
        using var repeatClose = await CloseAsync(creator, poll.Code);
        Assert.Equal(HttpStatusCode.NoContent, repeatClose.StatusCode);

        var results = await GetResultsAsync(creator, poll.Code);
        var details = await ReadPollAsync(creator, poll.Code);
        Assert.Equal("closed", results.Status);
        Assert.Equal("manual", results.CloseReason);
        Assert.Equal("manual", details.CloseReason);
        Assert.Equal(manualTime.UtcDateTime, details.ClosedAtUtc);
        Assert.Equal(manualTime.UtcDateTime, results.ClosedAtUtc);
        Assert.Equal(2, results.Revision);
        Assert.Equal(1, results.TotalVotes);
        Assert.Equal(manualTime.UtcDateTime, (await ReadStoredPollAsync(_factory, poll.Code)).ClosedAtUtc);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task CreatorCloseAtOrAfterExpiryKeepsTheExpiredReasonAndLeavesFinalizationToWorker(int offsetMilliseconds)
    {
        using var creator = _factory.NewSession();
        var poll = await CreateExpiringPollAsync(creator);
        _factory.Clock.SetUtcNow(ExpiryUtc.AddMilliseconds(offsetMilliseconds));

        using var closed = await CloseAsync(creator, poll.Code);
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);
        var pending = await ReadStoredPollAsync(_factory, poll.Code);
        Assert.Null(pending.ClosedAtUtc);
        AssertExpired(await GetResultsAsync(creator, poll.Code), revision: 0, totalVotes: 0);

        Assert.True(await FinalizeAsync(pending.Id));
        AssertExpired(await GetResultsAsync(creator, poll.Code), revision: 1, totalVotes: 0);
        Assert.Equal(ExpiryUtc.UtcDateTime, (await ReadStoredPollAsync(_factory, poll.Code)).ClosedAtUtc);
    }

    [Fact]
    public async Task RepeatedProcessingFinalizesOnlyOnceAndStoresTheOriginalExpiryTime()
    {
        using var creator = _factory.NewSession();
        var poll = await CreateExpiringPollAsync(creator);
        var code = poll.Code;
        var id = (await ReadStoredPollAsync(_factory, code)).Id;
        Assert.False(await FinalizeAsync(id));
        _factory.Clock.SetUtcNow(ExpiryUtc.AddMinutes(10));

        var attempts = await Task.WhenAll(FinalizeAsync(id), FinalizeAsync(id));
        Assert.Single(attempts, finalized => finalized);
        Assert.False(await FinalizeAsync(id));
        await RunExpiryPassAsync(_factory);
        Assert.Equal(0, await RunExpiryPassAsync(_factory));

        var stored = await ReadStoredPollAsync(_factory, code);
        Assert.Equal(ExpiryUtc.UtcDateTime, stored.ClosedAtUtc);
        Assert.Equal(1, stored.Revision);
        AssertExpired(await GetResultsAsync(creator, code), revision: 1, totalVotes: 0);
    }

    [Fact]
    public async Task SimultaneousVoteAtExpiryCannotCommitWhileWorkerFinalizes()
    {
        using var creator = _factory.NewSession();
        var poll = await CreateExpiringPollAsync(creator);
        using var beforeExpiry = _factory.NewSession();
        using var atExpiry = _factory.NewSession();
        await ReadPollAsync(beforeExpiry, poll.Code);
        await ReadPollAsync(atExpiry, poll.Code);
        await AcceptVoteAsync(beforeExpiry, poll.Code);
        var id = (await ReadStoredPollAsync(_factory, poll.Code)).Id;
        _factory.Clock.SetUtcNow(ExpiryUtc);

        var (vote, finalized) = await RunTogetherAsync(() => VoteAsync(atExpiry, poll.Code, optionNumber: 2), () => FinalizeAsync(id));
        using var rejected = vote;

        Assert.True(finalized);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        await AssertProblemCodeAsync(rejected, "poll_closed");
        AssertExpired(await GetResultsAsync(creator, poll.Code), revision: 2, totalVotes: 1);
        var stored = await ReadStoredPollAsync(_factory, poll.Code);
        Assert.Equal(2, stored.Revision);
        Assert.Equal(1, stored.TotalVotes);
    }

    [Fact]
    public async Task SimultaneousCreatorCloseAndWorkerKeepOnlyOneExpiryTransition()
    {
        using var creator = _factory.NewSession();
        var poll = await CreateExpiringPollAsync(creator);
        var id = (await ReadStoredPollAsync(_factory, poll.Code)).Id;
        var (connection, updates) = Listen(_factory);
        await using var watcher = connection;
        await StartAndJoinAsync(watcher, poll.Code);
        _factory.Clock.SetUtcNow(ExpiryUtc);

        var (close, finalized) = await RunTogetherAsync(() => CloseAsync(creator, poll.Code), () => FinalizeAsync(id));
        using var response = close;

        Assert.True(finalized);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AssertExpired(ReadSnapshot(await NextUpdateAsync(updates)), revision: 1, totalVotes: 0);
        AssertExpired(await GetResultsAsync(creator, poll.Code), revision: 1, totalVotes: 0);
        await AssertNoUpdateAsync(updates);
    }

    [Fact]
    public async Task HostedWorkerBroadcastsFinalResultsOnlyToJoinedPollWithoutAnotherVote()
    {
        await using var hosting = _factory.CreateHostWithExpiryWorker(intervalSeconds: 1);
        using var creator = hosting.NewSession();
        var poll = await CreateExpiringPollAsync(creator);
        var other = await CreatePollAsync(creator);
        var (first, firstUpdates) = Listen(hosting);
        var (second, secondUpdates) = Listen(hosting);
        var (unrelated, unrelatedUpdates) = Listen(hosting);
        await using var watcherA = first;
        await using var watcherB = second;
        await using var watcherOther = unrelated;
        await Task.WhenAll(StartAndJoinAsync(watcherA, poll.Code), StartAndJoinAsync(watcherB, poll.Code),
            StartAndJoinAsync(watcherOther, other.Code));
        using var voter = hosting.NewSession();
        await ReadPollAsync(voter, poll.Code);
        await AcceptVoteAsync(voter, poll.Code);
        Assert.Equal(1, ReadSnapshot(await NextUpdateAsync(firstUpdates)).Revision);
        Assert.Equal(1, ReadSnapshot(await NextUpdateAsync(secondUpdates)).Revision);

        _factory.Clock.SetUtcNow(ExpiryUtc);

        var result = ReadSnapshot(await NextUpdateAsync(firstUpdates));
        var duplicateObserver = ReadSnapshot(await NextUpdateAsync(secondUpdates));
        Assert.Equal(poll.Code, result.Code);
        Assert.Equal(poll.Code, duplicateObserver.Code);
        AssertExpired(result, revision: 2, totalVotes: 1);
        AssertExpired(duplicateObserver, revision: 2, totalVotes: 1);
        Assert.Equal(new[]
        {
            new PollOptionResultResponse(1, "Friday", 1, 100m),
            new PollOptionResultResponse(2, "Saturday", 0, 0m)
        }, result.Options);
        var stored = await ReadStoredPollAsync(hosting, poll.Code);
        Assert.Equal(ExpiryUtc.UtcDateTime, stored.ClosedAtUtc);
        Assert.Equal(2, stored.Revision);
        Assert.Equal(1, stored.TotalVotes);
        await RunExpiryPassAsync(hosting);
        await Task.WhenAll(AssertNoUpdateAsync(firstUpdates), AssertNoUpdateAsync(secondUpdates), AssertNoUpdateAsync(unrelatedUpdates));
        Assert.Equal("open", (await GetResultsAsync(creator, other.Code)).Status);
    }

    [Fact]
    public async Task FreshHostFinalizesAPollThatExpiredWhileThePreviousHostWasStopped()
    {
        var previousHost = new PollExpiryApiFactory();
        await using var restarted = previousHost.CreateHostWithExpiryWorker(intervalSeconds: 60);
        string code;
        await using (previousHost)
        {
            await previousHost.InitializeAsync();
            using var creator = previousHost.NewSession();
            code = (await CreateExpiringPollAsync(creator)).Code;
            Assert.Null((await ReadStoredPollAsync(previousHost, code)).ClosedAtUtc);
        }

        previousHost.Clock.SetUtcNow(ExpiryUtc.AddMinutes(1));
        using var restartedClient = restarted.NewSession();
        var stopwatch = Stopwatch.StartNew();
        var stored = await ReadStoredPollAsync(restarted, code);
        while (stored.ClosedAtUtc is null && stopwatch.Elapsed < RecheckLimit)
        {
            await Task.Delay(25, CancellationToken);
            stored = await ReadStoredPollAsync(restarted, code);
        }

        Assert.Equal(ExpiryUtc.UtcDateTime, stored.ClosedAtUtc);
        Assert.Equal(1, stored.Revision);
        AssertExpired(await GetResultsAsync(restartedClient, code), revision: 1, totalVotes: 0);
        Assert.Equal(0, await RunExpiryPassAsync(restarted));
    }

    private async Task<bool> FinalizeAsync(long id)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PollVotingService>().FinalizeExpiryAsync(id, CancellationToken);
    }

    private static Task<int> RunExpiryPassAsync(PollApiFactory factory) => factory.Services
        .GetRequiredService<PollExpiryBackgroundService>().ProcessDuePollsAsync(CancellationToken);

    private static Task<StoredPoll> ReadStoredPollAsync(PollApiFactory factory, string code) =>
        factory.WithDatabaseAsync((db, token) => db.Polls.AsNoTracking().Where(poll => poll.Code == code)
            .Select(poll => new StoredPoll(poll.Id, poll.ExpiresAtUtc, poll.ClosedAtUtc, poll.Revision,
                db.Votes.Count(vote => vote.PollId == poll.Id))).SingleAsync(token));

    private static Task<PollResponse> CreateExpiringPollAsync(HttpClient creator) => CreatePollAsync(creator, ExpiryUtc.ToString("O"), sendExpiry: true);

    private static async Task<PollResponse> CreatePollAsync(HttpClient creator, string? expiry = null, bool sendExpiry = false)
    {
        using var response = await PostPollAsync(creator, expiry, sendExpiry);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Assert.IsType<PollResponse>(await response.Content.ReadFromJsonAsync<PollResponse>(cancellationToken: CancellationToken));
    }

    private static Task<HttpResponseMessage> PostPollAsync(HttpClient creator, string? expiry, bool sendExpiry)
    {
        const string question = "Which day works best for the demo?";
        return sendExpiry
            ? creator.PostAsJsonAsync("/polls", new { question, options = ChoiceLabels, expiresAtUtc = expiry }, CancellationToken)
            : creator.PostAsJsonAsync("/polls", new { question, options = ChoiceLabels }, CancellationToken);
    }

    private static async Task<PollResponse> ReadPollAsync(HttpClient client, string code)
    {
        using var response = await client.GetAsync($"/polls/{code}", CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.IsType<PollResponse>(await response.Content.ReadFromJsonAsync<PollResponse>(cancellationToken: CancellationToken));
    }

    private static async Task<PollResultsResponse> GetResultsAsync(HttpClient client, string code)
    {
        using var response = await client.GetAsync($"/polls/{code}/results", CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.IsType<PollResultsResponse>(await response.Content.ReadFromJsonAsync<PollResultsResponse>(cancellationToken: CancellationToken));
    }

    private static Task<HttpResponseMessage> VoteAsync(HttpClient voter, string code, int optionNumber = 1) =>
        voter.PostAsJsonAsync($"/polls/{code}/vote", new { optionNumber }, CancellationToken);

    private static async Task AcceptVoteAsync(HttpClient voter, string code)
    {
        using var response = await VoteAsync(voter, code);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<HttpResponseMessage> CloseAsync(HttpClient creator, string code) =>
        creator.PutAsync($"/polls/{code}/closure", null, CancellationToken);

    private static async Task<(HttpResponseMessage Response, bool Finalized)> RunTogetherAsync(
        Func<Task<HttpResponseMessage>> send, Func<Task<bool>> finalize)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = RunAsync(send);
        var finalized = RunAsync(finalize);
        start.SetResult();
        await Task.WhenAll(response, finalized);
        return (await response, await finalized);

        async Task<T> RunAsync<T>(Func<Task<T>> action)
        {
            await start.Task;
            return await action();
        }
    }

    private static async Task AssertInvalidExpiryAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: CancellationToken);
        var errors = json.GetProperty("errors");
        Assert.True(errors.TryGetProperty("expiresAtUtc", out var expiryErrors));
        Assert.True(expiryErrors.GetArrayLength() > 0);
    }

    private static async Task AssertProblemCodeAsync(HttpResponseMessage response, string code)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: CancellationToken);
        Assert.Equal(code, json.GetProperty("code").GetString());
    }

    private static void AssertExpired(PollResultsResponse results, long revision, long totalVotes)
    {
        Assert.Equal("closed", results.Status);
        Assert.Equal("expired", results.CloseReason);
        Assert.Equal(ExpiryUtc.UtcDateTime, results.ExpiresAtUtc);
        Assert.Equal(ExpiryUtc.UtcDateTime, results.ClosedAtUtc);
        Assert.Equal(revision, results.Revision);
        Assert.Equal(totalVotes, results.TotalVotes);
    }

    private sealed record StoredPoll(long Id, DateTime? ExpiresAtUtc, DateTime? ClosedAtUtc, long Revision, int TotalVotes);
}
