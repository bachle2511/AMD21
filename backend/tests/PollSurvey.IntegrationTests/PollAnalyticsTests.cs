using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Domain;
using PollSurvey.Api.Services;
using Xunit;
using static PollSurvey.IntegrationTests.PollSignalRTestClient;

namespace PollSurvey.IntegrationTests;

public sealed class PollAnalyticsTests : IClassFixture<PollExpiryApiFactory>
{
    private const string CreatorCookieName = "poll-creator";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static DateTimeOffset InitialUtc => PollExpiryApiFactory.InitialUtc;
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;
    private readonly PollExpiryApiFactory _factory;

    public PollAnalyticsTests(PollExpiryApiFactory factory)
    {
        _factory = factory;
        _factory.Clock.SetUtcNow(InitialUtc);
    }

    [Theory]
    [InlineData("singleChoice", "Second")]
    [InlineData("yesNo", "No")]
    [InlineData("rating", "2")]
    public async Task CreatorGetsAnalyticsForSupportedTypesWithSqlMinuteGrouping(string questionType, string leadingLabel)
    {
        using var creator = _factory.NewSession();
        var poll = await CreatePollAsync(creator, questionType);
        var minute = InitialUtc.AddMinutes(10);
        await SeedVotesAsync(poll.Code, (2, minute.AddMinutes(3)), (2, minute.AddSeconds(59)),
            (1, minute.AddSeconds(5)), (2, minute.AddMilliseconds(400)));
        _factory.Clock.SetUtcNow(minute.AddMinutes(5));

        var (snapshot, payload) = await FetchAsync(creator, poll.Code, minute, minute.AddMinutes(4));

        Assert.Equal(poll.Code, snapshot.Code);
        Assert.Equal(questionType, snapshot.QuestionType);
        Assert.Equal("open", snapshot.Status);
        Assert.Equal(4, snapshot.Revision);
        Assert.Equal(4, snapshot.TotalVotes);
        Assert.Equal(new[] { At(minute, 3), At(minute.AddMinutes(3), 1) }, snapshot.VotesOverTime);
        Assert.Equal(At(minute, 3), snapshot.PeakVotingMinute);
        Assert.Equal(new PollAnalyticsTopOption(2, leadingLabel, 3), snapshot.TopOption);
        Assert.Equal(new[] { At(minute, 2), At(minute.AddMinutes(3), 1) }, snapshot.TopOptionTrend);
        AssertConsistentTotals(snapshot);
        AssertPublicAnalyticsShape(payload);
    }

    [Fact]
    public async Task BucketsAreChronologicalAndTiesUseEarliestMinuteAndLowestOptionNumber()
    {
        using var creator = _factory.NewSession();
        var poll = await CreatePollAsync(creator);
        var other = await CreatePollAsync(creator);
        var minute = InitialUtc.AddHours(1);
        var from = minute.AddMilliseconds(500);
        var to = minute.AddMinutes(4).AddMilliseconds(100);
        await SeedVotesAsync(poll.Code, (2, minute.AddMinutes(3).AddSeconds(20)),
            (1, from.AddMilliseconds(-1)), (2, from), (2, minute.AddSeconds(45)),
            (1, minute.AddMinutes(1).AddSeconds(2)), (1, minute.AddMinutes(2).AddMilliseconds(-1)),
            (1, minute.AddMinutes(3).AddSeconds(45)), (1, to));
        await SeedVotesAsync(other.Code, (2, from), (2, from.AddSeconds(10)), (2, from.AddSeconds(30)));
        _factory.Clock.SetUtcNow(to.AddMinutes(1));

        var (snapshot, _) = await FetchAsync(creator, poll.Code, from.ToOffset(TimeSpan.FromHours(7)), to.ToOffset(TimeSpan.FromHours(-4)));

        Assert.Equal(from.UtcDateTime, snapshot.FromUtc);
        Assert.Equal(to.UtcDateTime, snapshot.ToUtc);
        Assert.Equal(DateTimeKind.Utc, snapshot.FromUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, snapshot.ToUtc.Kind);
        Assert.Equal(6, snapshot.TotalVotes);
        Assert.Equal(8, snapshot.Revision);
        Assert.Equal(new[] { At(minute, 2), At(minute.AddMinutes(1), 2), At(minute.AddMinutes(3), 2) }, snapshot.VotesOverTime);
        Assert.All(snapshot.VotesOverTime, bucket => Assert.Equal(DateTimeKind.Utc, bucket.MinuteUtc.Kind));
        Assert.Equal(At(minute, 2), snapshot.PeakVotingMinute);
        Assert.Equal(new PollAnalyticsTopOption(1, "First", 3), snapshot.TopOption);
        Assert.Equal(new[] { At(minute.AddMinutes(1), 2), At(minute.AddMinutes(3), 1) }, snapshot.TopOptionTrend);
        AssertConsistentTotals(snapshot);
    }

    [Fact]
    public async Task RangeBoundariesPreserveSubMillisecondInputAgainstMillisecondSqlStorage()
    {
        using var creator = _factory.NewSession();
        var poll = await CreatePollAsync(creator);
        var minute = InitialUtc.AddMinutes(2);
        await SeedVotesAsync(poll.Code, (1, minute), (2, minute.AddMilliseconds(1)), (1, minute.AddMilliseconds(2)));
        var from = minute.AddTicks(1);
        var to = minute.AddMilliseconds(1).AddTicks(1);
        _factory.Clock.SetUtcNow(minute.AddMinutes(1));

        var (snapshot, _) = await FetchAsync(creator, poll.Code, from, to);

        Assert.Equal(from.UtcDateTime, snapshot.FromUtc);
        Assert.Equal(to.UtcDateTime, snapshot.ToUtc);
        Assert.Equal(1, snapshot.TotalVotes);
        Assert.Equal(3, snapshot.Revision);
        Assert.Equal(new PollAnalyticsTopOption(2, "Second", 1), snapshot.TopOption);
        Assert.Equal(At(minute, 1), Assert.Single(snapshot.VotesOverTime));
    }

    [Fact]
    public async Task CreatorCanOpenAnalyticsWithAnAsciiLowercaseCode()
    {
        using var creator = _factory.NewSession();
        var poll = await CreatePollAsync(creator);
        using var nativeClient = _factory.NewSession(handleCookies: false);
        // Browser creators use the canonical code in Location because the cookie path is exact.
        nativeClient.DefaultRequestHeaders.Add("Cookie", $"{CreatorCookieName}={poll.CreatorCredential}");

        var (snapshot, _) = await FetchAsync(nativeClient, poll.Code.ToLowerInvariant());

        Assert.Equal(poll.Code, snapshot.Code);
        AssertEmpty(snapshot);
    }

    [Fact]
    public async Task MissingAndWrongCreatorCredentialsCannotReadAnalytics()
    {
        using var creator = _factory.NewSession();
        var target = await CreatePollAsync(creator);
        using var otherCreator = _factory.NewSession();
        var other = await CreatePollAsync(otherCreator);
        using var voter = _factory.NewSession();
        await OpenPollAsync(voter, target.Code);
        using var missing = await voter.GetAsync($"/polls/{target.Code}/analytics", CancellationToken);
        await AssertProblemAsync(missing, HttpStatusCode.Unauthorized, "creator_credential_required");

        using var wrong = new HttpRequestMessage(HttpMethod.Get, $"/polls/{target.Code}/analytics");
        wrong.Headers.Add("Cookie", $"{CreatorCookieName}={other.CreatorCredential}");
        using var unauthenticated = _factory.NewSession(handleCookies: false);
        using var forbidden = await unauthenticated.SendAsync(wrong, CancellationToken);
        await AssertProblemAsync(forbidden, HttpStatusCode.Forbidden, "invalid_creator_credential");
    }

    [Theory]
    [InlineData("ZZZZZZZZ")]
    [InlineData("bad!")]
    public async Task MissingAndMalformedPollCodesReturnNotFound(string code)
    {
        using var anonymous = _factory.NewSession();
        using var response = await anonymous.GetAsync($"/polls/{code}/analytics", CancellationToken);
        await AssertProblemAsync(response, HttpStatusCode.NotFound, "poll_not_found");
    }

    [Fact]
    public async Task OpenTextAnswersDoNotBecomeVotesOrExposeTextThroughAnalytics()
    {
        const string privateText = "An example answer that must remain private";
        using var creator = _factory.NewSession();
        var text = await CreatePollAsync(creator, "openText");
        var unrelated = await CreatePollAsync(creator);
        using var voter = _factory.NewSession();
        await OpenPollAsync(voter, text.Code);
        using var accepted = await voter.PostAsJsonAsync($"/polls/{text.Code}/responses", new { answer = privateText }, CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        _factory.Clock.SetUtcNow(InitialUtc.AddMinutes(1));

        using var response = await creator.GetAsync($"/polls/{text.Code}/analytics", CancellationToken);
        await AssertProblemAsync(response, HttpStatusCode.Conflict, "question_type_mismatch");
        Assert.False((await response.Content.ReadAsStringAsync(CancellationToken)).Contains(privateText, StringComparison.Ordinal));
        AssertEmpty((await FetchAsync(creator, unrelated.Code)).Snapshot);
        var databaseCounts = await _factory.WithDatabaseAsync(async (db, token) =>
        {
            var id = await db.Polls.Where(row => row.Code == text.Code).Select(row => row.Id).SingleAsync(token);
            return (Responses: await db.OpenTextResponses.CountAsync(row => row.PollId == id, token),
                Votes: await db.Votes.CountAsync(row => row.PollId == id, token));
        });
        Assert.Equal(1, databaseCounts.Responses);
        Assert.Equal(0, databaseCounts.Votes);
    }

    [Fact]
    public async Task DefaultWindowIsTheLastTwentyFourHoursAndExclusiveAtNow()
    {
        using var creator = _factory.NewSession();
        var poll = await CreatePollAsync(creator);
        var now = InitialUtc.AddDays(2).AddMinutes(15);
        var from = now.AddHours(-24);
        await SeedVotesAsync(poll.Code, (1, from.AddMilliseconds(-1)), (2, from), (2, now.AddMilliseconds(-1)),
            (1, now), (1, now.AddMilliseconds(1)));
        _factory.Clock.SetUtcNow(now);

        var (snapshot, _) = await FetchAsync(creator, poll.Code);

        Assert.Equal(from.UtcDateTime, snapshot.FromUtc);
        Assert.Equal(now.UtcDateTime, snapshot.ToUtc);
        Assert.Equal(2, snapshot.TotalVotes);
        Assert.Equal(new PollAnalyticsTopOption(2, "Second", 2), snapshot.TopOption);
        Assert.Equal(new[] { At(from, 1), At(now.AddMinutes(-1), 1) }, snapshot.VotesOverTime);
    }

    [Fact]
    public async Task MissingSingleBoundaryIsResolvedFromNowOrFromExplicitEnd()
    {
        using var creator = _factory.NewSession();
        var poll = await CreatePollAsync(creator);
        var now = InitialUtc.AddDays(2);
        var explicitFrom = now.AddHours(-3);
        var explicitTo = now.AddHours(-2);
        _factory.Clock.SetUtcNow(now);

        var (fromOnly, _) = await FetchAsync(creator, poll.Code, from: explicitFrom);
        var (toOnly, _) = await FetchAsync(creator, poll.Code, to: explicitTo);

        Assert.Equal(explicitFrom.UtcDateTime, fromOnly.FromUtc);
        Assert.Equal(now.UtcDateTime, fromOnly.ToUtc);
        Assert.Equal(explicitTo.AddHours(-24).UtcDateTime, toOnly.FromUtc);
        Assert.Equal(explicitTo.UtcDateTime, toOnly.ToUtc);
        AssertEmpty(fromOnly);
        AssertEmpty(toOnly);
    }

    [Theory]
    [InlineData("from=")]
    [InlineData("from=later")]
    [InlineData("from=2030-01-01")]
    [InlineData("from=2030-01-01T00:00:00")]
    [InlineData("from=2030-01-01T00:00:00Z&from=2030-01-01T00:00:00Z")]
    [InlineData("from=2030-01-01T00:00:00Z&to=2030-01-01T00:00:00Z")]
    [InlineData("from=2030-01-02T00:00:00Z&to=2030-01-01T00:00:00Z")]
    [InlineData("from=2030-01-01T00:00:00Z&to=2030-01-08T00:00:00.0000001Z")]
    public async Task RejectsMalformedReversedEqualOrExcessiveRanges(string query)
    {
        using var creator = _factory.NewSession();
        var poll = await CreatePollAsync(creator);
        using var response = await creator.GetAsync($"/polls/{poll.Code}/analytics?{query}", CancellationToken);
        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "invalid_time_range");
    }

    [Fact]
    public async Task ExactlySevenDaysIsAcceptedAndEmptyHistoryUsesNullSummaries()
    {
        using var creator = _factory.NewSession();
        var poll = await CreatePollAsync(creator);
        var (snapshot, _) = await FetchAsync(creator, poll.Code, InitialUtc, InitialUtc.AddDays(7));
        Assert.Equal(InitialUtc.UtcDateTime, snapshot.FromUtc);
        Assert.Equal(InitialUtc.AddDays(7).UtcDateTime, snapshot.ToUtc);
        Assert.Equal(0, snapshot.Revision);
        AssertEmpty(snapshot);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnalyticsRemainAvailableAfterManualClosureOrAutomaticExpiry(bool expires)
    {
        using var creator = _factory.NewSession();
        var expiry = InitialUtc.AddHours(1);
        var poll = await CreatePollAsync(creator, expiresAt: expiry);
        var minute = InitialUtc.AddMinutes(10);
        await SeedVotesAsync(poll.Code, (2, minute), (2, minute.AddSeconds(5)), (1, minute.AddMinutes(1)));
        _factory.Clock.SetUtcNow(expires ? expiry : expiry.AddMilliseconds(-1));
        var (before, _) = await FetchAsync(creator, poll.Code, InitialUtc, expiry);
        if (expires)
        {
            await _factory.Services.GetRequiredService<PollExpiryBackgroundService>().ProcessDuePollsAsync(CancellationToken);
        }
        else
        {
            using var closed = await creator.PutAsync($"/polls/{poll.Code}/closure", null, CancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);
        }

        var (after, _) = await FetchAsync(creator, poll.Code, InitialUtc, expiry);

        Assert.Equal("closed", after.Status);
        Assert.Equal(before.Revision + 1, after.Revision);
        Assert.Equal(3, after.TotalVotes);
        Assert.Equal(before.VotesOverTime, after.VotesOverTime);
        Assert.Equal(before.PeakVotingMinute, after.PeakVotingMinute);
        Assert.Equal(before.TopOption, after.TopOption);
        Assert.Equal(before.TopOptionTrend, after.TopOptionTrend);
    }

    [Fact]
    public async Task ConcurrentVotesAndAnalyticsReturnCoherentRevisionsWithoutPublishingPrivateAnalytics()
    {
        using var creator = _factory.NewSession();
        var poll = await CreatePollAsync(creator);
        var code = poll.Code;
        var (connection, updates) = Listen(_factory);
        await using var watcher = connection;
        await StartAndJoinAsync(watcher, code);
        using var firstVoter = _factory.NewSession();
        using var secondVoter = _factory.NewSession();
        await OpenPollAsync(firstVoter, code);
        await OpenPollAsync(secondVoter, code);
        _factory.Clock.SetUtcNow(InitialUtc.AddMinutes(10));
        var from = InitialUtc;
        var to = InitialUtc.AddHours(1);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = new[] { VoteWhenReleasedAsync(firstVoter, 1), VoteWhenReleasedAsync(secondVoter, 2) };
        var reads = Enumerable.Range(0, 4).Select(_ => ReadWhenReleasedAsync()).ToArray();
        start.SetResult();
        await Task.WhenAll(Task.WhenAll(writes), Task.WhenAll(reads));

        foreach (var read in reads)
        {
            var snapshot = await read;
            Assert.InRange(snapshot.Revision, 0, 2);
            Assert.Equal(snapshot.Revision, snapshot.TotalVotes);
            AssertConsistentTotals(snapshot);
        }

        var (final, _) = await FetchAsync(creator, code, from, to);
        Assert.Equal(2, final.Revision);
        Assert.Equal(2, final.TotalVotes);
        Assert.Equal(new PollAnalyticsTopOption(1, "First", 1), final.TopOption);
        AssertConsistentTotals(final);
        foreach (var payload in new[] { await NextUpdateAsync(updates), await NextUpdateAsync(updates) })
        {
            Assert.False(payload.TryGetProperty("votesOverTime", out _));
            Assert.False(payload.TryGetProperty("peakVotingMinute", out _));
            Assert.False(payload.TryGetProperty("topOption", out _));
            Assert.False(payload.TryGetProperty("topOptionTrend", out _));
        }

        async Task VoteWhenReleasedAsync(HttpClient voter, int optionNumber)
        {
            await start.Task;
            using var response = await voter.PostAsJsonAsync($"/polls/{code}/vote", new { optionNumber }, CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        async Task<PollAnalyticsResponse> ReadWhenReleasedAsync()
        {
            await start.Task;
            return (await FetchAsync(creator, code, from, to)).Snapshot;
        }
    }

    private static async Task<CreatedPoll> CreatePollAsync(HttpClient creator, string questionType = "singleChoice", DateTimeOffset? expiresAt = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["question"] = "How should we prepare for the demo?",
            ["questionType"] = questionType
        };
        if (questionType == "singleChoice")
        {
            body["options"] = new[] { "First", "Second" };
        }

        if (expiresAt is not null)
        {
            body["expiresAtUtc"] = expiresAt.Value.ToString("O");
        }

        using var response = await creator.PostAsJsonAsync("/polls", body, CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var poll = Assert.IsType<PollResponse>(await response.Content.ReadFromJsonAsync<PollResponse>(cancellationToken: CancellationToken));
        var credential = response.Headers.GetValues("Set-Cookie").Select(value => SetCookieHeaderValue.Parse(value))
            .SingleOrDefault(cookie => cookie.Name.Value == CreatorCookieName)?.Value.Value;
        Assert.NotNull(credential);
        return new CreatedPoll(poll.Code, credential);
    }

    private Task<int> SeedVotesAsync(string code, params (byte OptionNumber, DateTimeOffset VotedAt)[] fixtureVotes) =>
        _factory.WithDatabaseAsync(async (db, token) =>
        {
            var poll = await db.Polls.SingleAsync(row => row.Code == code, token);
            db.Votes.AddRange(fixtureVotes.Select(vote => new Vote
            {
                PollId = poll.Id,
                OptionNumber = vote.OptionNumber,
                VoterHash = RandomNumberGenerator.GetBytes(32),
                VotedAtUtc = vote.VotedAt.UtcDateTime
            }));
            poll.Revision += fixtureVotes.Length;
            return await db.SaveChangesAsync(token);
        });

    private static async Task OpenPollAsync(HttpClient voter, string code)
    {
        using var response = await voter.GetAsync($"/polls/{code}", CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<(PollAnalyticsResponse Snapshot, JsonElement Payload)> FetchAsync(
        HttpClient creator, string code, DateTimeOffset? from = null, DateTimeOffset? to = null)
    {
        var query = new List<string>();
        if (from is not null)
        {
            query.Add($"from={Uri.EscapeDataString(from.Value.ToString("O"))}");
        }

        if (to is not null)
        {
            query.Add($"to={Uri.EscapeDataString(to.Value.ToString("O"))}");
        }

        var path = $"/polls/{code}/analytics" + (query.Count == 0 ? string.Empty : $"?{string.Join('&', query)}");
        using var response = await creator.GetAsync(path, CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var data = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: CancellationToken);
        return (Assert.IsType<PollAnalyticsResponse>(data.Deserialize<PollAnalyticsResponse>(JsonOptions)), data);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: CancellationToken);
        Assert.Equal(code, problem.GetProperty("code").GetString());
    }

    private static PollMinuteVotes At(DateTimeOffset minute, long votes) => new(minute.UtcDateTime, votes);

    private static void AssertEmpty(PollAnalyticsResponse snapshot)
    {
        Assert.Equal(0, snapshot.TotalVotes);
        Assert.Empty(snapshot.VotesOverTime);
        Assert.Null(snapshot.PeakVotingMinute);
        Assert.Null(snapshot.TopOption);
        Assert.Empty(snapshot.TopOptionTrend);
    }

    private static void AssertConsistentTotals(PollAnalyticsResponse snapshot)
    {
        if (snapshot.TotalVotes == 0)
        {
            AssertEmpty(snapshot);
            return;
        }

        Assert.Equal(snapshot.TotalVotes, snapshot.VotesOverTime.Sum(bucket => bucket.Votes));
        Assert.Equal(snapshot.VotesOverTime.OrderByDescending(bucket => bucket.Votes).ThenBy(bucket => bucket.MinuteUtc).First(),
            snapshot.PeakVotingMinute);
        var topOption = Assert.IsType<PollAnalyticsTopOption>(snapshot.TopOption);
        Assert.InRange(topOption.Votes, 1, snapshot.TotalVotes);
        Assert.Equal(topOption.Votes, snapshot.TopOptionTrend.Sum(bucket => bucket.Votes));
    }

    private static void AssertPublicAnalyticsShape(JsonElement payload)
    {
        Assert.Equal(new[]
        {
            "code", "fromUtc", "peakVotingMinute", "questionType", "revision", "status", "toUtc", "topOption", "topOptionTrend",
            "totalVotes", "votesOverTime"
        }, payload.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.All(payload.GetProperty("votesOverTime").EnumerateArray(), AssertMinuteShape);
        Assert.All(payload.GetProperty("topOptionTrend").EnumerateArray(), AssertMinuteShape);
        AssertMinuteShape(payload.GetProperty("peakVotingMinute"));
        Assert.Equal(new[] { "label", "optionNumber", "votes" },
            payload.GetProperty("topOption").EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));

        static void AssertMinuteShape(JsonElement bucket) => Assert.Equal(new[] { "minuteUtc", "votes" },
            bucket.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    private sealed record CreatedPoll(string Code, string CreatorCredential);
}
