using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Domain;
using PollSurvey.Api.Security;
using Xunit;

namespace PollSurvey.IntegrationTests;

public sealed class PollWorkflowTests(PollApiFactory factory) : IClassFixture<PollApiFactory>
{
    private const string CreatorCookieName = "poll-creator";
    private const string VoterCookieName = "__Host-poll-voter";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreatesPollAndRetrievesItsDetails()
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator);
        Assert.Equal($"/polls/{created.Poll.Code}", created.Location.OriginalString);
        Assert.Equal(created.Location.OriginalString, created.CreatorCookie.Path.Value);

        using var anonymous = factory.NewSession();
        using var response = await anonymous.GetAsync($"/polls/{created.Poll.Code.ToLowerInvariant()}", CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var retrieved = await ReadJsonAsync<PollResponse>(response);
        Assert.Equal(created.Poll.Code, retrieved.Code);
        Assert.Equal(created.Poll.Question, retrieved.Question);
        Assert.Equal(created.Poll.ShareUrl, retrieved.ShareUrl);
        Assert.Equal("singleChoice", retrieved.QuestionType);
        Assert.Equal("open", retrieved.Status);
        Assert.Equal(new[] { new PollOptionResponse(1, "Friday"), new PollOptionResponse(2, "Saturday") }, retrieved.Options);
        ReadCookie(response, VoterCookieName);
    }

    [Fact]
    public async Task AcceptsAnonymousVoteWithSecureSessionCookie()
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator);
        using var voter = factory.NewSession();
        var cookie = await OpenPollAsync(voter, created.Poll.Code);

        Assert.Equal("/", cookie.Path.Value);
        Assert.True(cookie.Secure);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, cookie.SameSite);
        Assert.False(cookie.Domain.HasValue);
        Assert.Null(cookie.Expires);
        Assert.Null(cookie.MaxAge);

        using var voted = await VoteAsync(voter, created.Poll.Code, 1);
        Assert.Equal(HttpStatusCode.OK, voted.StatusCode);
        var body = await ReadJsonAsync<VoteReceipt>(voted);
        Assert.True(body.Accepted);
        Assert.Equal(DateTimeKind.Utc, body.VotedAtUtc.Kind);
        var text = await voted.Content.ReadAsStringAsync(CancellationToken);
        Assert.False(text.Contains(cookie.Value.Value!, StringComparison.Ordinal));
        Assert.False(text.Contains("voterHash", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public async Task RejectsOptionNumbersOutsideSupportedRange(int optionNumber)
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator);
        using var voter = factory.NewSession();
        await OpenPollAsync(voter, created.Poll.Code);

        using var response = await VoteAsync(voter, created.Poll.Code, optionNumber);
        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "invalid_option");
        Assert.Equal(0, (await ReadResultsAsync(voter, created.Poll.Code)).Revision);
    }

    [Fact]
    public async Task RejectsOptionNumberThatExistsOnlyInAnotherPoll()
    {
        using var creator = factory.NewSession();
        var first = await CreatePollAsync(creator);
        var second = await CreatePollAsync(creator, "Friday", "Saturday", "Sunday");
        Assert.Contains(second.Poll.Options, option => option.OptionNumber == 3);

        using var voter = factory.NewSession();
        await OpenPollAsync(voter, first.Poll.Code);
        using var response = await VoteAsync(voter, first.Poll.Code, 3);
        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "invalid_option");
        Assert.Equal(0, (await ReadResultsAsync(voter, first.Poll.Code)).TotalVotes);
        Assert.Equal(0, (await ReadResultsAsync(voter, second.Poll.Code)).TotalVotes);
    }

    [Fact]
    public async Task RejectsRepeatVoteInTheSameSession()
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator);
        using var voter = factory.NewSession();
        await OpenPollAsync(voter, created.Poll.Code);

        await AcceptVoteAsync(voter, created.Poll.Code, 1);
        using var repeated = await VoteAsync(voter, created.Poll.Code, 2);
        await AssertProblemAsync(repeated, HttpStatusCode.Conflict, "duplicate_vote");
        var result = await ReadResultsAsync(voter, created.Poll.Code);
        Assert.Equal(1, result.Revision);
        Assert.Equal(1, result.TotalVotes);
    }

    [Fact]
    public async Task AllowsSeparateVoterSessions()
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator);
        using var first = factory.NewSession();
        using var second = factory.NewSession();
        await OpenPollAsync(first, created.Poll.Code);
        await OpenPollAsync(second, created.Poll.Code);

        await AcceptVoteAsync(first, created.Poll.Code, 1);
        await AcceptVoteAsync(second, created.Poll.Code, 2);
        var stored = await ReadPollFromDatabaseAsync(created.Poll.Code);
        Assert.Equal(2, stored.Poll.Revision);
        Assert.Equal(2, stored.Votes.Length);
        Assert.False(stored.Votes[0].VoterHash.SequenceEqual(stored.Votes[1].VoterHash));
    }

    [Fact]
    public async Task ReturnsAllOptionsWithAccurateCountsAndPercentages()
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator, "Friday", "Saturday", "Sunday");
        var code = created.Poll.Code;

        var empty = await ReadResultsAsync(creator, code);
        Assert.Equal(0, empty.Revision);
        Assert.Equal(0, empty.TotalVotes);
        Assert.Equal(3, empty.Options.Count);
        Assert.All(empty.Options, option =>
        {
            Assert.Equal(0, option.Votes);
            Assert.Equal(0m, option.Percentage);
        });

        foreach (var optionNumber in new[] { 1, 1, 2 })
        {
            using var voter = factory.NewSession();
            await OpenPollAsync(voter, code);
            await AcceptVoteAsync(voter, code, optionNumber);
        }

        var result = await ReadResultsAsync(creator, code);
        Assert.Equal(code, result.Code);
        Assert.Equal("open", result.Status);
        Assert.Equal(3, result.Revision);
        Assert.Equal(3, result.TotalVotes);
        Assert.Equal(new[]
        {
            new ResultOption(1, "Friday", 2, 66.67m),
            new ResultOption(2, "Saturday", 1, 33.33m),
            new ResultOption(3, "Sunday", 0, 0m)
        }, result.Options);
    }

    [Fact]
    public async Task RejectsMissingAndWrongCreatorCredentials()
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator);
        var code = created.Poll.Code;
        using var otherCreator = factory.NewSession();
        var otherPoll = await CreatePollAsync(otherCreator);
        using var anonymous = factory.NewSession(handleCookies: false);

        using var missing = await CloseAsync(anonymous, code);
        await AssertProblemAsync(missing, HttpStatusCode.Unauthorized, "creator_credential_required");
        using var wrong = new HttpRequestMessage(HttpMethod.Put, $"/polls/{code}/closure");
        wrong.Headers.Add("Cookie", $"{CreatorCookieName}={otherPoll.CreatorCookie.Value}");
        using var forbidden = await anonymous.SendAsync(wrong, CancellationToken);
        await AssertProblemAsync(forbidden, HttpStatusCode.Forbidden, "invalid_creator_credential");
        using var malformed = new HttpRequestMessage(HttpMethod.Put, $"/polls/{code}/closure");
        malformed.Headers.Add("Cookie", $"{CreatorCookieName}={new string('A', 42)}B");
        using var malformedResponse = await anonymous.SendAsync(malformed, CancellationToken);
        await AssertProblemAsync(malformedResponse, HttpStatusCode.Forbidden, "invalid_creator_credential");

        var result = await ReadResultsAsync(anonymous, code);
        Assert.Equal("open", result.Status);
        Assert.Null(result.ClosedAtUtc);
        Assert.Equal(0, result.Revision);
    }

    [Fact]
    public async Task AllowsCreatorToCloseAndKeepsRepeatedCloseIdempotent()
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator);
        var code = created.Poll.Code;
        using var first = await CloseAsync(creator, code);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        var closed = await ReadResultsAsync(creator, code);

        using var second = await CloseAsync(creator, code);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        var repeated = await ReadResultsAsync(creator, code);
        Assert.Equal("closed", repeated.Status);
        Assert.Equal("manual", repeated.CloseReason);
        Assert.Equal(1, repeated.Revision);
        Assert.Equal(DateTimeKind.Utc, Assert.IsType<DateTime>(repeated.ClosedAtUtc).Kind);
        Assert.Equal(closed.ClosedAtUtc, repeated.ClosedAtUtc);
    }

    [Fact]
    public async Task RejectsVotesAfterClosureAndPreservesExistingVotes()
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator);
        var code = created.Poll.Code;
        using var first = factory.NewSession();
        using var second = factory.NewSession();
        await OpenPollAsync(first, code);
        await OpenPollAsync(second, code);
        await AcceptVoteAsync(first, code, 1);

        using var closed = await CloseAsync(creator, code);
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);
        using var rejected = await VoteAsync(second, code, 2);
        await AssertProblemAsync(rejected, HttpStatusCode.Conflict, "poll_closed");

        var stored = await ReadPollFromDatabaseAsync(code);
        Assert.Equal(2, stored.Poll.Revision);
        Assert.Equal(1, Assert.Single(stored.Votes).OptionNumber);
    }

    [Fact]
    public async Task SimultaneousVotesFromOneSessionCommitExactlyOneVote()
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator);
        var code = created.Poll.Code;
        using var voter = factory.NewSession();
        await OpenPollAsync(voter, code);

        var responses = await SendTogetherAsync(() => VoteAsync(voter, code, 1), () => VoteAsync(voter, code, 2));
        using var first = responses[0];
        using var second = responses[1];
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        var rejected = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        await AssertProblemAsync(rejected, HttpStatusCode.Conflict, "duplicate_vote");

        var stored = await ReadPollFromDatabaseAsync(code);
        Assert.Single(stored.Votes);
        Assert.Equal(1, stored.Poll.Revision);
    }

    [Fact]
    public async Task ConcurrentVoteAndCloseCommitAConsistentFinalState()
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator);
        var code = created.Poll.Code;
        using var voter = factory.NewSession();
        await OpenPollAsync(voter, code);

        var responses = await SendTogetherAsync(() => VoteAsync(voter, code, 1), () => CloseAsync(creator, code));
        using var vote = responses[0];
        using var close = responses[1];
        Assert.Equal(HttpStatusCode.NoContent, close.StatusCode);
        var expectedVoteCount = vote.StatusCode == HttpStatusCode.OK ? 1 : 0;
        if (expectedVoteCount == 0)
        {
            await AssertProblemAsync(vote, HttpStatusCode.Conflict, "poll_closed");
        }

        var result = await ReadResultsAsync(voter, code);
        var stored = await ReadPollFromDatabaseAsync(code);
        Assert.Equal("closed", result.Status);
        Assert.Equal("manual", result.CloseReason);
        Assert.Equal(expectedVoteCount, result.TotalVotes);
        Assert.Equal(expectedVoteCount + 1, result.Revision);
        Assert.Equal(result.Revision, stored.Poll.Revision);
        Assert.Equal(result.ClosedAtUtc, stored.Poll.ClosedAtUtc);
        Assert.Equal(expectedVoteCount, stored.Votes.Length);
        Assert.All(stored.Votes, row => Assert.True(row.VotedAtUtc <= stored.Poll.ClosedAtUtc));
    }

    [Fact]
    public async Task PersistsPollOptionsVoteAndOnlyCredentialHashesInSqlServer()
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator);
        var code = created.Poll.Code;
        using var voter = factory.NewSession();
        var voterCookie = await OpenPollAsync(voter, code);
        using var voteResponse = await VoteAsync(voter, code, 2);
        Assert.Equal(HttpStatusCode.OK, voteResponse.StatusCode);
        var receipt = await ReadJsonAsync<VoteReceipt>(voteResponse);

        var stored = await ReadPollFromDatabaseAsync(code);
        var vote = Assert.Single(stored.Votes);
        Assert.Equal(created.Poll.Question, stored.Poll.Question);
        Assert.Equal(PollQuestionType.SingleChoice, stored.Poll.QuestionType);
        Assert.Equal(DateTimeKind.Utc, stored.Poll.CreatedAtUtc.Kind);
        Assert.Equal(new[] { "Friday", "Saturday" }, stored.Poll.Options.OrderBy(option => option.OptionNumber).Select(option => option.Label));
        Assert.Equal(stored.Poll.Id, vote.PollId);
        Assert.Equal(2, vote.OptionNumber);
        Assert.Equal(receipt.VotedAtUtc, vote.VotedAtUtc);
        Assert.Equal(DateTimeKind.Utc, vote.VotedAtUtc.Kind);

        var creatorBytes = WebEncoders.Base64UrlDecode(created.CreatorCookie.Value.Value!);
        var protectedVoter = WebEncoders.Base64UrlDecode(voterCookie.Value.Value!);
        var voterBytes = factory.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("PollSurvey.Api.VoterCookie.v1").Unprotect(protectedVoter);
        Assert.True(CryptographicOperations.FixedTimeEquals(SHA256.HashData(creatorBytes), stored.Poll.OwnerHash));
        Assert.True(CryptographicOperations.FixedTimeEquals(SHA256.HashData(voterBytes), vote.VoterHash));
        Assert.False(vote.VoterHash.SequenceEqual(stored.Poll.OwnerHash));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("AB")]
    public async Task RejectsVoteWithoutValidVoterCredential(string? cookieValue)
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator);
        using var anonymous = factory.NewSession(handleCookies: false);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/polls/{created.Poll.Code}/vote")
        {
            Content = JsonContent.Create(new { optionNumber = 1 })
        };
        if (cookieValue is not null)
        {
            request.Headers.Add("Cookie", $"{VoterCookieName}={cookieValue}");
        }

        using var response = await anonymous.SendAsync(request, CancellationToken);
        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "invalid_voter");
    }

    [Fact]
    public async Task RejectsCrossOriginVoteAndClosureWithValidCookies()
    {
        using var creator = factory.NewSession();
        var created = await CreatePollAsync(creator);
        var code = created.Poll.Code;
        using var voter = factory.NewSession();
        await OpenPollAsync(voter, code);

        using var vote = new HttpRequestMessage(HttpMethod.Post, $"/polls/{code}/vote")
        {
            Content = JsonContent.Create(new { optionNumber = 1 })
        };
        using var close = new HttpRequestMessage(HttpMethod.Put, $"/polls/{code}/closure");
        vote.Headers.Add("Origin", "https://untrusted.test");
        close.Headers.Add("Origin", "https://untrusted.test");
        using var voteResult = await voter.SendAsync(vote, CancellationToken);
        using var closeResult = await creator.SendAsync(close, CancellationToken);
        await AssertProblemAsync(voteResult, HttpStatusCode.Forbidden, "invalid_origin");
        await AssertProblemAsync(closeResult, HttpStatusCode.Forbidden, "invalid_origin");

        var stored = await ReadPollFromDatabaseAsync(code);
        Assert.Null(stored.Poll.ClosedAtUtc);
        Assert.Empty(stored.Votes);
        Assert.Equal(0, stored.Poll.Revision);
    }

    [Fact]
    public async Task RejectsVoteOnExpiredPollAndReportsItsEffectiveClosure()
    {
        var now = DateTime.UtcNow;
        var code = await SeedPollAsync(PollQuestionType.SingleChoice, now.AddHours(-2), now.AddHours(-1));
        using var voter = factory.NewSession();
        await OpenPollAsync(voter, code);

        using var response = await VoteAsync(voter, code, 1);
        await AssertProblemAsync(response, HttpStatusCode.Conflict, "poll_closed");
        var results = await ReadResultsAsync(voter, code);
        Assert.Equal("closed", results.Status);
        Assert.Equal("expired", results.CloseReason);
        Assert.NotNull(results.ExpiresAtUtc);
        Assert.Equal(results.ExpiresAtUtc, results.ClosedAtUtc);
        Assert.Equal(0, results.TotalVotes);
        Assert.Equal(0, results.Revision);
    }

    [Fact]
    public async Task RejectsVoteOnAnIncompatibleQuestionType()
    {
        var code = await SeedPollAsync(PollQuestionType.OpenText, DateTime.UtcNow);
        using var voter = factory.NewSession();
        await OpenPollAsync(voter, code);

        using var response = await VoteAsync(voter, code, 1);
        await AssertProblemAsync(response, HttpStatusCode.Conflict, "question_type_mismatch");
        var stored = await ReadPollFromDatabaseAsync(code);
        Assert.Empty(stored.Votes);
        Assert.Equal(0, stored.Poll.Revision);
    }

    private Task<string> SeedPollAsync(PollQuestionType type, DateTime createdAtUtc, DateTime? expiresAtUtc = null) =>
        factory.WithDatabaseAsync(async (db, cancellationToken) =>
        {
            var poll = new Poll
            {
                Code = PollCodeGenerator.Generate(),
                Question = "Integration test poll",
                QuestionType = type,
                OwnerHash = RandomNumberGenerator.GetBytes(32),
                CreatedAtUtc = createdAtUtc,
                ExpiresAtUtc = expiresAtUtc,
                Options = type == PollQuestionType.SingleChoice
                    ? [new PollOption { OptionNumber = 1, Label = "Friday" }, new PollOption { OptionNumber = 2, Label = "Saturday" }]
                    : []
            };
            db.Polls.Add(poll);
            await db.SaveChangesAsync(cancellationToken);
            return poll.Code;
        });

    private Task<StoredPoll> ReadPollFromDatabaseAsync(string code) =>
        factory.WithDatabaseAsync(async (db, cancellationToken) =>
        {
            var poll = await db.Polls.AsNoTracking().Include(row => row.Options)
                .SingleAsync(row => row.Code == code, cancellationToken);
            var votes = await db.Votes.AsNoTracking().Where(row => row.PollId == poll.Id).ToArrayAsync(cancellationToken);
            return new StoredPoll(poll, votes);
        });

    private static async Task<CreatedPoll> CreatePollAsync(HttpClient client, params string[] options)
    {
        using var response = await client.PostAsJsonAsync("/polls", new
        {
            question = "Which day works best for the demo?",
            questionType = "singleChoice",
            options = options.Length == 0 ? ["Friday", "Saturday"] : options
        }, CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var location = response.Headers.Location;
        Assert.NotNull(location);
        return new CreatedPoll(await ReadJsonAsync<PollResponse>(response), location, ReadCookie(response, CreatorCookieName));
    }

    private static async Task<SetCookieHeaderValue> OpenPollAsync(HttpClient client, string code)
    {
        using var response = await client.GetAsync($"/polls/{code}", CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return ReadCookie(response, VoterCookieName);
    }

    private static async Task<PollResults> ReadResultsAsync(HttpClient client, string code)
    {
        using var response = await client.GetAsync($"/polls/{code}/results", CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync<PollResults>(response);
    }

    private static Task<HttpResponseMessage> VoteAsync(HttpClient client, string code, int optionNumber) =>
        client.PostAsJsonAsync($"/polls/{code}/vote", new { optionNumber }, CancellationToken);

    private static async Task AcceptVoteAsync(HttpClient client, string code, int optionNumber)
    {
        using var response = await VoteAsync(client, code, optionNumber);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<HttpResponseMessage> CloseAsync(HttpClient client, string code) =>
        client.PutAsync($"/polls/{code}/closure", null, CancellationToken);

    private static async Task<HttpResponseMessage[]> SendTogetherAsync(
        Func<Task<HttpResponseMessage>> first, Func<Task<HttpResponseMessage>> second)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRequest = SendAsync(first);
        var secondRequest = SendAsync(second);
        start.SetResult();
        return await Task.WhenAll(firstRequest, secondRequest);

        async Task<HttpResponseMessage> SendAsync(Func<Task<HttpResponseMessage>> send)
        {
            await start.Task;
            return await send();
        }
    }

    private static SetCookieHeaderValue ReadCookie(HttpResponseMessage response, string name)
    {
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var headers));
        return Assert.Single(headers.Select(header => SetCookieHeaderValue.Parse(header)), cookie => cookie.Name.Value == name);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var problem = await ReadJsonAsync<JsonDocument>(response);
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
    }

    private static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response) where T : class =>
        Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>(cancellationToken: CancellationToken));

    private sealed record CreatedPoll(PollResponse Poll, Uri Location, SetCookieHeaderValue CreatorCookie);
    private sealed record StoredPoll(Poll Poll, Vote[] Votes);
    private sealed record VoteReceipt(bool Accepted, DateTime VotedAtUtc);
    private sealed record PollResults(string Code, string Status, DateTime? ExpiresAtUtc, DateTime? ClosedAtUtc,
        string? CloseReason, long Revision, long TotalVotes, IReadOnlyList<ResultOption> Options);
    private sealed record ResultOption(byte OptionNumber, string Label, long Votes, decimal Percentage);
}
