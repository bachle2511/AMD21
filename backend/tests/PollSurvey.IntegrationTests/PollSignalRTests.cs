using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using PollSurvey.Api.Contracts.Polls;
using Xunit;
using static PollSurvey.IntegrationTests.PollSignalRTestClient;

namespace PollSurvey.IntegrationTests;

public sealed class PollSignalRTests(PollApiFactory factory) : IClassFixture<PollApiFactory>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConnectsAndReceivesCommittedResultsFromCanonicalGroup()
    {
        using var creator = factory.NewSession();
        var code = await CreatePollAsync(creator);
        var (connection, updates) = Listen();
        await using var hub = connection;
        await hub.StartAsync(CancellationToken);
        Assert.Equal(HubConnectionState.Connected, hub.State);
        Assert.NotNull(hub.ConnectionId);
        await hub.InvokeAsync("JoinPoll", code.ToLowerInvariant(), CancellationToken);

        using var voter = await OpenVoterSessionAsync(code);
        await AcceptVoteAsync(voter, code, 1);

        var payload = await NextUpdateAsync(updates);
        var snapshot = ReadSnapshot(payload);
        Assert.Equal(code, snapshot.Code);
        Assert.Equal("open", snapshot.Status);
        Assert.Equal(1, snapshot.Revision);
        Assert.Equal(1, snapshot.TotalVotes);
        Assert.Equal(new[]
        {
            new PollOptionResultResponse(1, "Friday", 1, 100m),
            new PollOptionResultResponse(2, "Saturday", 0, 0m)
        }, snapshot.Options);
        Assert.True(JsonElement.DeepEquals(payload, await ReadRestResultsAsync(voter, code)));
        AssertPublicPayloadShape(payload);
    }

    [Theory]
    [InlineData("invalid", "invalid_poll_code")]
    [InlineData("ZZZZZZZZ", "poll_not_found")]
    public async Task RejectsInvalidAndNonexistentPollCodes(string code, string expectedError)
    {
        var (connection, _) = Listen();
        await using var hub = connection;
        await hub.StartAsync(CancellationToken);

        var error = await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("JoinPoll", code, CancellationToken));

        Assert.Contains(expectedError, error.Message, StringComparison.Ordinal);
        Assert.Equal(HubConnectionState.Connected, hub.State);
    }

    [Fact]
    public async Task RejectsForeignBrowserOriginAtNegotiation()
    {
        var (connection, _) = Listen(origin: "https://untrusted.test");
        await using var hub = connection;

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => hub.StartAsync(CancellationToken));

        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
    }

    [Fact]
    public async Task DoesNotBroadcastDuplicateOrInvalidVotes()
    {
        using var creator = factory.NewSession();
        var code = await CreatePollAsync(creator);
        var (connection, updates) = Listen();
        await using var hub = connection;
        await StartAndJoinAsync(hub, code);
        using var voter = await OpenVoterSessionAsync(code);
        await AcceptVoteAsync(voter, code, 1);
        Assert.Equal(1, ReadSnapshot(await NextUpdateAsync(updates)).Revision);

        using var duplicate = await VoteAsync(voter, code, 1);
        using var invalid = await VoteAsync(voter, code, 3);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        await AssertNoUpdateAsync(updates);

        using var secondVoter = await OpenVoterSessionAsync(code);
        await AcceptVoteAsync(secondVoter, code, 2);
        Assert.Equal(2, ReadSnapshot(await NextUpdateAsync(updates)).Revision);
    }

    [Fact]
    public async Task DoesNotBroadcastWhenSqlTransactionRollsBack()
    {
        using var creator = factory.NewSession();
        var code = await CreatePollAsync(creator);
        // For this isolated test poll, the revision update will overflow after inserting the vote.
        Assert.Equal(1, await factory.WithDatabaseAsync((db, token) => db.Polls.Where(poll => poll.Code == code)
            .ExecuteUpdateAsync(poll => poll.SetProperty(row => row.Revision, long.MaxValue), token)));
        var (connection, updates) = Listen();
        await using var hub = connection;
        await StartAndJoinAsync(hub, code);
        using var voter = await OpenVoterSessionAsync(code);

        using var rejected = await VoteAsync(voter, code, 1);
        Assert.Equal(HttpStatusCode.InternalServerError, rejected.StatusCode);
        await AssertNoUpdateAsync(updates);

        var snapshot = ReadSnapshot(await ReadRestResultsAsync(creator, code));
        Assert.Equal(long.MaxValue, snapshot.Revision);
        Assert.Equal(0, snapshot.TotalVotes);
    }

    [Fact]
    public async Task BroadcastsClosureOnceAndKeepsTheVoteHistory()
    {
        using var creator = factory.NewSession();
        var code = await CreatePollAsync(creator);
        var (connection, updates) = Listen();
        await using var hub = connection;
        await StartAndJoinAsync(hub, code);
        using var voter = await OpenVoterSessionAsync(code);
        await AcceptVoteAsync(voter, code, 1);
        await NextUpdateAsync(updates);

        using var firstClose = await creator.PutAsync($"/polls/{code}/closure", null, CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, firstClose.StatusCode);
        var payload = await NextUpdateAsync(updates);
        var closed = ReadSnapshot(payload);
        Assert.Equal("closed", closed.Status);
        Assert.Equal("manual", closed.CloseReason);
        Assert.NotNull(closed.ClosedAtUtc);
        Assert.Equal(2, closed.Revision);
        Assert.Equal(1, closed.TotalVotes);
        Assert.True(JsonElement.DeepEquals(payload, await ReadRestResultsAsync(creator, code)));

        using var repeated = await creator.PutAsync($"/polls/{code}/closure", null, CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);
        await AssertNoUpdateAsync(updates);
        Assert.Equal(2, ReadSnapshot(await ReadRestResultsAsync(creator, code)).Revision);
    }

    [Fact]
    public async Task BroadcastsToEveryClientInOnlyTheRequestedGroup()
    {
        using var creator = factory.NewSession();
        var firstCode = await CreatePollAsync(creator);
        var secondCode = await CreatePollAsync(creator);
        var (connectionA, updatesA) = Listen();
        var (connectionB, updatesB) = Listen();
        var (connectionC, updatesC) = Listen();
        await using var hubA = connectionA;
        await using var hubB = connectionB;
        await using var hubC = connectionC;
        await Task.WhenAll(StartAndJoinAsync(hubA, firstCode), StartAndJoinAsync(hubB, firstCode), StartAndJoinAsync(hubC, secondCode));

        using var firstVoter = await OpenVoterSessionAsync(firstCode);
        await AcceptVoteAsync(firstVoter, firstCode, 1);
        var first = await NextUpdateAsync(updatesA);
        var second = await NextUpdateAsync(updatesB);
        Assert.Equal(firstCode, ReadSnapshot(first).Code);
        Assert.True(JsonElement.DeepEquals(first, second));
        await AssertNoUpdateAsync(updatesC);

        using var secondVoter = await OpenVoterSessionAsync(secondCode);
        await AcceptVoteAsync(secondVoter, secondCode, 2);
        Assert.Equal(secondCode, ReadSnapshot(await NextUpdateAsync(updatesC)).Code);
        await Task.WhenAll(AssertNoUpdateAsync(updatesA), AssertNoUpdateAsync(updatesB));
    }

    [Fact]
    public async Task StopsDeliveringAfterLeavingACanonicalGroup()
    {
        using var creator = factory.NewSession();
        var code = await CreatePollAsync(creator);
        var (stillWatching, continuingUpdates) = Listen();
        var (leaving, stoppedUpdates) = Listen();
        await using var current = stillWatching;
        await using var former = leaving;
        await Task.WhenAll(StartAndJoinAsync(current, code), StartAndJoinAsync(former, code));
        await former.InvokeAsync("LeavePoll", code.ToLowerInvariant(), CancellationToken);

        using var voter = await OpenVoterSessionAsync(code);
        await AcceptVoteAsync(voter, code, 1);

        Assert.Equal(code, ReadSnapshot(await NextUpdateAsync(continuingUpdates)).Code);
        await AssertNoUpdateAsync(stoppedUpdates);
    }

    [Fact]
    public async Task AutomaticallyReconnectsThenRejoinsAndSynchronizesThroughRest()
    {
        using var creator = factory.NewSession();
        var code = await CreatePollAsync(creator);
        var reconnecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowReconnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reconnected = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        WebSocket? firstSocket = null;
        var (connection, updates) = Listen(beforeSocketConnect: token =>
                firstSocket is null ? Task.CompletedTask : allowReconnect.Task.WaitAsync(token),
            afterSocketConnect: socket => firstSocket ??= socket);
        await using var hub = connection;
        hub.Reconnecting += _ =>
        {
            reconnecting.TrySetResult();
            return Task.CompletedTask;
        };
        hub.Reconnected += id =>
        {
            reconnected.TrySetResult(id);
            return Task.CompletedTask;
        };
        await StartAndJoinAsync(hub, code);
        var initialConnectionId = hub.ConnectionId;

        try
        {
            Assert.NotNull(firstSocket);
            firstSocket.Abort();
            await reconnecting.Task.WaitAsync(Timeout, CancellationToken);
            using var offlineVoter = await OpenVoterSessionAsync(code);
            await AcceptVoteAsync(offlineVoter, code, 1);
        }
        finally
        {
            allowReconnect.TrySetResult();
        }

        var newConnectionId = await reconnected.Task.WaitAsync(Timeout, CancellationToken);
        Assert.NotNull(newConnectionId);
        Assert.NotEqual(initialConnectionId, newConnectionId);
        await hub.InvokeAsync("JoinPoll", code, CancellationToken);
        var recovered = ReadSnapshot(await ReadRestResultsAsync(creator, code));
        Assert.Equal(1, recovered.Revision);
        Assert.Equal(1, recovered.TotalVotes);

        using var nextVoter = await OpenVoterSessionAsync(code);
        await AcceptVoteAsync(nextVoter, code, 2);
        var live = ReadSnapshot(await NextUpdateAsync(updates));
        Assert.Equal(2, live.Revision);
        Assert.Equal(2, live.TotalVotes);
    }

    [Fact]
    public async Task ConcurrentVotesProduceCoherentRevisionSnapshotsWithoutRequiringDeliveryOrder()
    {
        using var creator = factory.NewSession();
        var code = await CreatePollAsync(creator);
        var (connection, updates) = Listen();
        await using var hub = connection;
        await StartAndJoinAsync(hub, code);
        using var firstVoter = await OpenVoterSessionAsync(code);
        using var secondVoter = await OpenVoterSessionAsync(code);

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRequest = VoteWhenReleasedAsync(firstVoter, 1);
        var secondRequest = VoteWhenReleasedAsync(secondVoter, 2);
        start.SetResult();
        await Task.WhenAll(firstRequest, secondRequest);

        var first = await NextUpdateAsync(updates);
        var second = await NextUpdateAsync(updates);
        var snapshots = new[] { ReadSnapshot(first), ReadSnapshot(second) };
        Assert.Equal(new long[] { 1, 2 }, snapshots.Select(snapshot => snapshot.Revision).Order());
        Assert.All(snapshots, snapshot =>
        {
            Assert.Equal(code, snapshot.Code);
            Assert.Equal(snapshot.Revision, snapshot.TotalVotes);
            Assert.Equal(snapshot.TotalVotes, snapshot.Options.Sum(option => option.Votes));
            Assert.Equal(100m, snapshot.Options.Sum(option => option.Percentage));
        });
        var newest = snapshots[0].Revision > snapshots[1].Revision ? first : second;
        Assert.True(JsonElement.DeepEquals(newest, await ReadRestResultsAsync(creator, code)));

        async Task VoteWhenReleasedAsync(HttpClient voter, int optionNumber)
        {
            await start.Task;
            await AcceptVoteAsync(voter, code, optionNumber);
        }
    }

    private (HubConnection Connection, ChannelReader<JsonElement> Updates) Listen(
        string? origin = null, Func<CancellationToken, Task>? beforeSocketConnect = null, Action<WebSocket>? afterSocketConnect = null) =>
        PollSignalRTestClient.Listen(factory, origin, beforeSocketConnect, afterSocketConnect);

    private async Task<HttpClient> OpenVoterSessionAsync(string code)
    {
        var voter = factory.NewSession();
        try
        {
            using var response = await voter.GetAsync($"/polls/{code}", CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return voter;
        }
        catch
        {
            voter.Dispose();
            throw;
        }
    }

    private static async Task<string> CreatePollAsync(HttpClient creator)
    {
        using var response = await creator.PostAsJsonAsync("/polls", new
        {
            question = "Which day works best for the demo?",
            options = new[] { "Friday", "Saturday" }
        }, CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var poll = await response.Content.ReadFromJsonAsync<PollResponse>(cancellationToken: CancellationToken);
        return Assert.IsType<PollResponse>(poll).Code;
    }

    private static Task<HttpResponseMessage> VoteAsync(HttpClient voter, string code, int optionNumber) =>
        voter.PostAsJsonAsync($"/polls/{code}/vote", new { optionNumber }, CancellationToken);

    private static async Task AcceptVoteAsync(HttpClient voter, string code, int optionNumber)
    {
        using var response = await VoteAsync(voter, code, optionNumber);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<JsonElement> ReadRestResultsAsync(HttpClient client, string code)
    {
        using var response = await client.GetAsync($"/polls/{code}/results", CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: CancellationToken);
    }

    private static void AssertPublicPayloadShape(JsonElement payload)
    {
        Assert.Equal(new[] { "averageRating", "closeReason", "closedAtUtc", "code", "expiresAtUtc", "options", "questionType", "revision", "status", "totalVotes" },
            payload.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.All(payload.GetProperty("options").EnumerateArray(), option => Assert.Equal(
            new[] { "label", "optionNumber", "percentage", "votes" },
            option.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)));
    }
}
