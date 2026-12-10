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
using PollSurvey.Api.Services;
using Xunit;
using static PollSurvey.IntegrationTests.PollSignalRTestClient;

namespace PollSurvey.IntegrationTests;

public sealed class PollQuestionTypeTests : IClassFixture<PollExpiryApiFactory>
{
    private const string Question = "What do you think of the demo?";
    private const string VoterCookieName = "__Host-poll-voter";
    private const string CreatorCookieName = "poll-creator";
    private static readonly string[] Choices = ["RED", "Blue", "Green"];
    private static DateTimeOffset StartUtc => PollExpiryApiFactory.InitialUtc;
    private static DateTimeOffset ExpiryUtc => StartUtc.AddMinutes(1);
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;
    private readonly PollExpiryApiFactory _factory;

    public PollQuestionTypeTests(PollExpiryApiFactory factory)
    {
        _factory = factory;
        _factory.Clock.SetUtcNow(StartUtc);
    }

    [Theory]
    [InlineData(null, PollQuestionType.SingleChoice)]
    [InlineData("singleChoice", PollQuestionType.SingleChoice)]
    [InlineData("yesNo", PollQuestionType.YesNo)]
    [InlineData("rating", PollQuestionType.Rating)]
    [InlineData("openText", PollQuestionType.OpenText)]
    public async Task CreatesDeterministicOptionsAndPersistsApprovedQuestionType(string? requestedType, PollQuestionType expectedType)
    {
        using var creator = _factory.NewSession();
        var poll = await CreatePollAsync(creator, requestedType);
        var expectedNames = expectedType switch
        {
            PollQuestionType.SingleChoice => Choices,
            PollQuestionType.YesNo => ["Yes", "No"],
            PollQuestionType.Rating => ["1", "2", "3", "4", "5"],
            PollQuestionType.OpenText => [],
            _ => throw new InvalidOperationException("Unsupported test case.")
        };

        Assert.Equal(requestedType ?? "singleChoice", poll.QuestionType);
        var expectedOptions = expectedNames.Select((label, index) => new PollOptionResponse((byte)(index + 1), label));
        Assert.Equal(expectedOptions, poll.Options);
        Assert.Equal(expectedOptions, (await OpenPollAsync(creator, poll.Code)).Options);
        var stored = await ReadStoredAsync(poll.Code);
        Assert.Equal(expectedType, stored.Poll.QuestionType);
        Assert.Equal(expectedOptions, stored.Poll.Options.OrderBy(option => option.OptionNumber)
            .Select(option => new PollOptionResponse(option.OptionNumber, option.Label)));
        Assert.Empty(stored.Votes);
        Assert.Empty(stored.Responses);

        var json = await ReadResultsAsync(creator, poll.Code);
        var results = ReadSnapshot(json);
        Assert.Equal(poll.QuestionType, results.QuestionType);
        Assert.Equal(0, results.TotalVotes);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("averageRating").ValueKind);
        Assert.All(results.Options, option =>
        {
            Assert.Equal(0, option.Votes);
            Assert.Equal(0m, option.Percentage);
        });
        if (expectedType == PollQuestionType.OpenText)
        {
            Assert.Equal(0, json.GetProperty("responseCount").GetInt64());
        }
        else
        {
            Assert.False(json.TryGetProperty("responseCount", out _));
        }
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("YesNo")]
    [InlineData("")]
    [InlineData(null)]
    public async Task RejectsInvalidOrExplicitNullQuestionTypes(string? questionType)
    {
        using var creator = _factory.NewSession();
        using var response = await creator.PostAsJsonAsync("/polls", new { question = Question, questionType }, CancellationToken);
        await AssertValidationErrorAsync(response, "questionType");
    }

    [Theory]
    [InlineData("yesNo")]
    [InlineData("rating")]
    [InlineData("openText")]
    public async Task RejectsSuppliedOptionsForQuestionTypesWithServerDefinedChoices(string questionType)
    {
        using var creator = _factory.NewSession();
        using var custom = await creator.PostAsJsonAsync("/polls", new { question = Question, questionType, options = Choices }, CancellationToken);
        await AssertValidationErrorAsync(custom, "options");
        using var empty = await creator.PostAsJsonAsync("/polls", new { question = Question, questionType, options = Array.Empty<string>() }, CancellationToken);
        await AssertValidationErrorAsync(empty, "options");
    }

    [Theory]
    [InlineData("yesNo")]
    [InlineData("rating")]
    public async Task StoresTypedVotesAndBroadcastsTheDistributionAndWeightedAverage(string questionType)
    {
        using var creator = _factory.NewSession();
        var code = (await CreatePollAsync(creator, questionType)).Code;
        var (connection, updates) = Listen(_factory);
        await using var watcher = connection;
        await StartAndJoinAsync(watcher, code);
        var selected = questionType == "rating" ? new[] { 1, 1, 3, 5 } : [1, 1, 2];
        JsonElement lastUpdate = default;
        for (var index = 0; index < selected.Length; index++)
        {
            using var voter = _factory.NewSession();
            await OpenPollAsync(voter, code);
            using var accepted = await VoteAsync(voter, code, selected[index]);
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
            lastUpdate = await NextUpdateAsync(updates);
            Assert.Equal(index + 1, ReadSnapshot(lastUpdate).Revision);
        }

        var results = ReadSnapshot(lastUpdate);
        Assert.Equal(questionType, results.QuestionType);
        Assert.Equal(selected.Length, results.TotalVotes);
        Assert.Equal(questionType == "rating" ? 2.50m : (decimal?)null, results.AverageRating);
        Assert.Equal(questionType == "rating" ? new long[] { 2, 0, 1, 0, 1 } : [2, 1], results.Options.Select(option => option.Votes));
        Assert.Equal(questionType == "rating" ? new[] { 50m, 0m, 25m, 0m, 25m } : [66.67m, 33.33m],
            results.Options.Select(option => option.Percentage));
        Assert.True(JsonElement.DeepEquals(lastUpdate, await ReadResultsAsync(creator, code)));
        var stored = await ReadStoredAsync(code);
        Assert.Equal(selected, stored.Votes.Select(vote => (int)vote.OptionNumber));
        Assert.Empty(stored.Responses);
        Assert.Equal(selected.Length, stored.Poll.Revision);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public async Task RejectsOutOfRangeRatingsWithoutWritingAVote(int rating)
    {
        using var creator = _factory.NewSession();
        var code = (await CreatePollAsync(creator, "rating")).Code;
        using var voter = _factory.NewSession();
        await OpenPollAsync(voter, code);
        using var rejected = await VoteAsync(voter, code, rating);
        await AssertProblemAsync(rejected, HttpStatusCode.BadRequest, "invalid_option");
        var results = ReadSnapshot(await ReadResultsAsync(voter, code));
        Assert.Null(results.AverageRating);
        Assert.Equal(0, results.TotalVotes);
        Assert.Equal(0, results.Revision);
    }

    [Fact]
    public async Task PersistsTrimmedTextAndBroadcastsOnlyTheCommittedPublicCount()
    {
        const string answer = "A private suggestion from a respondent";
        using var creator = _factory.NewSession();
        var code = (await CreatePollAsync(creator, "openText")).Code;
        var (first, firstQueue) = Listen(_factory);
        var (second, secondQueue) = Listen(_factory);
        await using var firstWatcher = first;
        await using var secondWatcher = second;
        await Task.WhenAll(StartAndJoinAsync(firstWatcher, code), StartAndJoinAsync(secondWatcher, code));
        using var voter = _factory.NewSession();
        using var opened = await voter.GetAsync($"/polls/{code}", CancellationToken);
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        var headers = opened.Headers.GetValues("Set-Cookie");
        var cookie = Assert.Single(headers.Select(value => SetCookieHeaderValue.Parse(value)),
            candidate => candidate.Name.Value == VoterCookieName);

        using var accepted = await SubmitTextAsync(voter, code, $"  {answer}\t ");
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        var eventJson = await NextUpdateAsync(firstQueue);
        Assert.True(JsonElement.DeepEquals(eventJson, await NextUpdateAsync(secondQueue)));
        using var publicClient = _factory.NewSession();
        Assert.True(JsonElement.DeepEquals(eventJson, await ReadResultsAsync(publicClient, code)));
        Assert.Equal(new[]
        {
            "averageRating", "closeReason", "closedAtUtc", "code", "expiresAtUtc", "options", "questionType", "responseCount", "revision", "status", "totalVotes"
        }, eventJson.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        var snapshot = ReadSnapshot(eventJson);
        Assert.Equal("openText", snapshot.QuestionType);
        Assert.Equal(1, eventJson.GetProperty("responseCount").GetInt64());
        Assert.Equal(1, snapshot.Revision);
        Assert.Equal(0, snapshot.TotalVotes);
        Assert.Empty(snapshot.Options);
        Assert.Null(snapshot.AverageRating);
        Assert.False(eventJson.GetRawText().Contains(answer, StringComparison.Ordinal));

        using var duplicate = await SubmitTextAsync(voter, code, "Second private answer");
        await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, "duplicate_response");
        using var invalid = await SubmitTextAsync(voter, code, " ");
        await AssertProblemAsync(invalid, HttpStatusCode.BadRequest, "invalid_answer");
        await Task.WhenAll(AssertNoUpdateAsync(firstQueue), AssertNoUpdateAsync(secondQueue));

        var page = await GetAnswerPageAsync(creator, code);
        var ownerItem = Assert.Single(page.Items);
        Assert.Equal(answer, ownerItem.Answer);
        Assert.Equal(StartUtc.UtcDateTime, ownerItem.SubmittedAtUtc);
        Assert.Null(page.NextCursor);
        var stored = await ReadStoredAsync(code);
        var persisted = Assert.Single(stored.Responses);
        Assert.Equal(persisted.Id, ownerItem.Id);
        Assert.Equal(answer, persisted.Answer);
        Assert.Equal(ownerItem.SubmittedAtUtc, persisted.SubmittedAtUtc);
        Assert.Equal(DateTimeKind.Utc, persisted.SubmittedAtUtc.Kind);
        Assert.Empty(stored.Votes);
        Assert.Equal(1, stored.Poll.Revision);
        var voterToken = _factory.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("PollSurvey.Api.VoterCookie.v1").Unprotect(WebEncoders.Base64UrlDecode(cookie.Value.Value!));
        Assert.True(CryptographicOperations.FixedTimeEquals(SHA256.HashData(voterToken), persisted.VoterHash));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t ")]
    [InlineData(null)]
    public async Task RejectsEmptyOpenTextAnswers(string? answer)
    {
        using var creator = _factory.NewSession();
        var code = (await CreatePollAsync(creator, "openText")).Code;
        using var voter = _factory.NewSession();
        await OpenPollAsync(voter, code);
        using var rejected = await SubmitTextAsync(voter, code, answer);
        await AssertProblemAsync(rejected, HttpStatusCode.BadRequest, "invalid_answer");
        Assert.Empty((await ReadStoredAsync(code)).Responses);
    }

    [Fact]
    public async Task EnforcesTheThousandCharacterLimitAfterTrimming()
    {
        using var creator = _factory.NewSession();
        var code = (await CreatePollAsync(creator, "openText")).Code;
        using var voter = _factory.NewSession();
        await OpenPollAsync(voter, code);
        using var tooLong = await SubmitTextAsync(voter, code, new string('a', 1001));
        await AssertProblemAsync(tooLong, HttpStatusCode.BadRequest, "invalid_answer");
        using var accepted = await SubmitTextAsync(voter, code, $" {new string('a', 1000)} ");
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        Assert.Equal(1000, Assert.Single((await ReadStoredAsync(code)).Responses).Answer.Length);
    }

    [Fact]
    public async Task RejectsResponsesWithoutVoterCredentialAndRejectsWrongEndpointForType()
    {
        using var creator = _factory.NewSession();
        var text = (await CreatePollAsync(creator, "openText")).Code;
        var yesNo = (await CreatePollAsync(creator, "yesNo")).Code;
        using var voter = _factory.NewSession();
        using var noCookie = await SubmitTextAsync(voter, text, "An answer");
        await AssertProblemAsync(noCookie, HttpStatusCode.BadRequest, "invalid_voter");
        await OpenPollAsync(voter, text);
        using var voteOnText = await VoteAsync(voter, text, 1);
        await AssertProblemAsync(voteOnText, HttpStatusCode.Conflict, "question_type_mismatch");
        using var textOnVote = await SubmitTextAsync(voter, yesNo, "An answer");
        await AssertProblemAsync(textOnVote, HttpStatusCode.Conflict, "question_type_mismatch");
        using var listOnVote = await creator.GetAsync($"/polls/{yesNo}/responses", CancellationToken);
        await AssertProblemAsync(listOnVote, HttpStatusCode.Conflict, "question_type_mismatch");
    }

    [Fact]
    public async Task PrivateAnswerListRejectsMissingOrWrongOwnerCredential()
    {
        using var creator = _factory.NewSession();
        var code = (await CreatePollAsync(creator, "openText")).Code;
        using var voter = _factory.NewSession();
        await OpenPollAsync(voter, code);
        using var accepted = await SubmitTextAsync(voter, code, "Visible only to the creator");
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);

        using var missing = await voter.GetAsync($"/polls/{code}/responses", CancellationToken);
        await AssertProblemAsync(missing, HttpStatusCode.Unauthorized, "creator_credential_required");
        using var wrong = new HttpRequestMessage(HttpMethod.Get, $"/polls/{code}/responses");
        wrong.Headers.Add("Cookie", $"{CreatorCookieName}={new string('A', 43)}");
        using var unauthenticated = _factory.NewSession(handleCookies: false);
        using var forbidden = await unauthenticated.SendAsync(wrong, CancellationToken);
        await AssertProblemAsync(forbidden, HttpStatusCode.Forbidden, "invalid_creator_credential");
        Assert.Equal("Visible only to the creator", Assert.Single((await GetAnswerPageAsync(creator, code)).Items).Answer);
    }

    [Fact]
    public async Task OwnerCanPageByIncreasingIdWithoutReturningIdentities()
    {
        using var creator = _factory.NewSession();
        var code = (await CreatePollAsync(creator, "openText")).Code;
        foreach (var answer in new[] { "first", "second", "third" })
        {
            using var voter = _factory.NewSession();
            await OpenPollAsync(voter, code);
            using var accepted = await SubmitTextAsync(voter, code, answer);
            Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        }

        var first = await GetAnswerPageAsync(creator, code, "?limit=2");
        Assert.Equal(new[] { "first", "second" }, first.Items.Select(item => item.Answer));
        Assert.Equal(first.Items[1].Id, first.NextCursor);
        Assert.True(first.Items[0].Id < first.Items[1].Id);
        var second = await GetAnswerPageAsync(creator, code, $"?limit=2&after={first.NextCursor}");
        var last = Assert.Single(second.Items);
        Assert.Equal("third", last.Answer);
        Assert.True(last.Id > first.Items[1].Id);
        Assert.Null(second.NextCursor);
        Assert.All(first.Items.Concat(second.Items), item => Assert.Equal(StartUtc.UtcDateTime, item.SubmittedAtUtc));
        Assert.Empty((await GetAnswerPageAsync(creator, code, $"?after={last.Id}")).Items);
    }

    [Theory]
    [InlineData("limit=0")]
    [InlineData("limit=101")]
    [InlineData("after=0")]
    [InlineData("after=invalid")]
    public async Task RejectsInvalidPagination(string query)
    {
        using var creator = _factory.NewSession();
        var code = (await CreatePollAsync(creator, "openText")).Code;
        using var rejected = await creator.GetAsync($"/polls/{code}/responses?{query}", CancellationToken);
        await AssertProblemAsync(rejected, HttpStatusCode.BadRequest, "invalid_pagination");
    }

    [Fact]
    public async Task ConcurrentTextSubmissionsInOneSessionPersistAtMostOneAnswer()
    {
        using var creator = _factory.NewSession();
        var code = (await CreatePollAsync(creator, "openText")).Code;
        using var voter = _factory.NewSession();
        await OpenPollAsync(voter, code);
        var (first, second) = await TogetherAsync(() => SubmitTextAsync(voter, code, "First"), () => SubmitTextAsync(voter, code, "Second"));
        using var firstResponse = first;
        using var secondResponse = second;
        var responses = new[] { firstResponse, secondResponse };
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.NoContent);
        var rejected = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        await AssertProblemAsync(rejected, HttpStatusCode.Conflict, "duplicate_response");
        var stored = await ReadStoredAsync(code);
        Assert.Single(stored.Responses);
        Assert.Empty(stored.Votes);
        Assert.Equal(1, stored.Poll.Revision);
    }

    [Theory]
    [InlineData("singleChoice", false)]
    [InlineData("singleChoice", true)]
    [InlineData("yesNo", false)]
    [InlineData("yesNo", true)]
    [InlineData("rating", false)]
    [InlineData("rating", true)]
    [InlineData("openText", false)]
    [InlineData("openText", true)]
    public async Task EveryTypeClosesAndPreservesAcceptedData(string questionType, bool expires)
    {
        using var creator = _factory.NewSession();
        var code = (await CreatePollAsync(creator, questionType, withExpiry: true)).Code;
        using var voter = _factory.NewSession();
        using var secondVoter = _factory.NewSession();
        await OpenPollAsync(voter, code);
        await OpenPollAsync(secondVoter, code);
        using var accepted = await SubmitForTypeAsync(voter, code, questionType);
        Assert.Equal(questionType == "openText" ? HttpStatusCode.NoContent : HttpStatusCode.OK, accepted.StatusCode);

        var closeAt = expires ? ExpiryUtc : ExpiryUtc.AddMilliseconds(-1);
        _factory.Clock.SetUtcNow(closeAt);
        if (expires)
        {
            await _factory.Services.GetRequiredService<PollExpiryBackgroundService>().ProcessDuePollsAsync(CancellationToken);
        }
        else
        {
            using var closed = await CloseAsync(creator, code);
            Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);
        }

        var resultJson = await ReadResultsAsync(creator, code);
        var result = ReadSnapshot(resultJson);
        Assert.Equal("closed", result.Status);
        Assert.Equal(expires ? "expired" : "manual", result.CloseReason);
        Assert.Equal(closeAt.UtcDateTime, result.ClosedAtUtc);
        Assert.Equal(2, result.Revision);
        Assert.Equal(questionType == "openText" ? 0 : 1, result.TotalVotes);
        if (questionType == "openText")
        {
            Assert.Equal(1, resultJson.GetProperty("responseCount").GetInt64());
        }

        using var rejected = await SubmitForTypeAsync(secondVoter, code, questionType);
        await AssertProblemAsync(rejected, HttpStatusCode.Conflict, "poll_closed");
        var stored = await ReadStoredAsync(code);
        Assert.Equal(closeAt.UtcDateTime, stored.Poll.ClosedAtUtc);
        Assert.Equal(2, stored.Poll.Revision);
        Assert.Equal(questionType == "openText" ? 1 : 0, stored.Responses.Length);
        Assert.Equal(questionType == "openText" ? 0 : 1, stored.Votes.Length);
    }

    [Fact]
    public async Task ConcurrentTextSubmissionAndCreatorClosurePersistAConsistentState()
    {
        using var creator = _factory.NewSession();
        var code = (await CreatePollAsync(creator, "openText")).Code;
        using var voter = _factory.NewSession();
        await OpenPollAsync(voter, code);

        var (answer, closure) = await TogetherAsync(() => SubmitTextAsync(voter, code, "Concurrent answer"), () => CloseAsync(creator, code));
        using var submitted = answer;
        using var closed = closure;
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);
        var accepted = submitted.StatusCode == HttpStatusCode.NoContent;
        if (!accepted)
        {
            await AssertProblemAsync(submitted, HttpStatusCode.Conflict, "poll_closed");
        }

        var stored = await ReadStoredAsync(code);
        Assert.Equal(StartUtc.UtcDateTime, stored.Poll.ClosedAtUtc);
        Assert.Equal(accepted ? 2 : 1, stored.Poll.Revision);
        Assert.Equal(accepted ? 1 : 0, stored.Responses.Length);
        Assert.Empty(stored.Votes);
    }

    [Fact]
    public async Task TextSubmissionAtExpiryCannotCommitAlongsideTheWorker()
    {
        using var creator = _factory.NewSession();
        var code = (await CreatePollAsync(creator, "openText", withExpiry: true)).Code;
        using var voter = _factory.NewSession();
        await OpenPollAsync(voter, code);
        var id = (await ReadStoredAsync(code)).Poll.Id;
        _factory.Clock.SetUtcNow(ExpiryUtc);

        var (answer, finalized) = await TogetherAsync(() => SubmitTextAsync(voter, code, "Late answer"), () => FinalizeExpiryAsync(id));
        using var rejected = answer;
        Assert.True(finalized);
        await AssertProblemAsync(rejected, HttpStatusCode.Conflict, "poll_closed");
        var stored = await ReadStoredAsync(code);
        Assert.Empty(stored.Responses);
        Assert.Equal(ExpiryUtc.UtcDateTime, stored.Poll.ClosedAtUtc);
        Assert.Equal(1, stored.Poll.Revision);
    }

    private static async Task<PollResponse> CreatePollAsync(HttpClient creator, string? type, bool withExpiry = false)
    {
        var body = new Dictionary<string, object?> { ["question"] = Question };
        if (type is null or "singleChoice")
        {
            body["options"] = Choices;
        }

        if (type is not null)
        {
            body["questionType"] = type;
        }

        if (withExpiry)
        {
            body["expiresAtUtc"] = ExpiryUtc.ToString("O");
        }

        using var response = await creator.PostAsJsonAsync("/polls", body, CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Assert.IsType<PollResponse>(await response.Content.ReadFromJsonAsync<PollResponse>(cancellationToken: CancellationToken));
    }

    private static async Task<PollResponse> OpenPollAsync(HttpClient client, string code)
    {
        using var response = await client.GetAsync($"/polls/{code}", CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.IsType<PollResponse>(await response.Content.ReadFromJsonAsync<PollResponse>(cancellationToken: CancellationToken));
    }

    private static Task<HttpResponseMessage> VoteAsync(HttpClient client, string code, int optionNumber) =>
        client.PostAsJsonAsync($"/polls/{code}/vote", new { optionNumber }, CancellationToken);

    private static Task<HttpResponseMessage> SubmitTextAsync(HttpClient client, string code, string? answer) =>
        client.PostAsJsonAsync($"/polls/{code}/responses", new { answer }, CancellationToken);

    private static Task<HttpResponseMessage> SubmitForTypeAsync(HttpClient client, string code, string type) =>
        type == "openText" ? SubmitTextAsync(client, code, "A type-appropriate answer") : VoteAsync(client, code, 1);

    private static Task<HttpResponseMessage> CloseAsync(HttpClient creator, string code) =>
        creator.PutAsync($"/polls/{code}/closure", null, CancellationToken);

    private async Task<bool> FinalizeExpiryAsync(long id)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PollVotingService>().FinalizeExpiryAsync(id, CancellationToken);
    }

    private Task<StoredPoll> ReadStoredAsync(string code) => _factory.WithDatabaseAsync(async (db, token) =>
    {
        var poll = await db.Polls.AsNoTracking().Include(row => row.Options).SingleAsync(row => row.Code == code, token);
        var votes = await db.Votes.AsNoTracking().Where(row => row.PollId == poll.Id).OrderBy(row => row.Id).ToArrayAsync(token);
        var answers = await db.OpenTextResponses.AsNoTracking().Where(row => row.PollId == poll.Id).OrderBy(row => row.Id).ToArrayAsync(token);
        return new StoredPoll(poll, votes, answers);
    });

    private static async Task<JsonElement> ReadResultsAsync(HttpClient client, string code)
    {
        using var response = await client.GetAsync($"/polls/{code}/results", CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: CancellationToken);
    }

    private static async Task<AnswerPage> GetAnswerPageAsync(HttpClient client, string code, string query = "")
    {
        using var response = await client.GetAsync($"/polls/{code}/responses{query}", CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: CancellationToken);
        Assert.Equal(new[] { "items", "nextCursor" }, json.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.All(json.GetProperty("items").EnumerateArray(), item => Assert.Equal(new[] { "answer", "id", "submittedAtUtc" },
            item.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)));
        var items = json.GetProperty("items").EnumerateArray().Select(item => new AnswerItem(item.GetProperty("id").GetInt64(),
            item.GetProperty("answer").GetString(), item.GetProperty("submittedAtUtc").GetDateTime())).ToArray();
        var cursor = json.GetProperty("nextCursor");
        return new AnswerPage(items, cursor.ValueKind == JsonValueKind.Null ? null : cursor.GetInt64());
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: CancellationToken);
        Assert.Equal(code, problem.GetProperty("code").GetString());
    }

    private static async Task AssertValidationErrorAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: CancellationToken);
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _));
    }

    private static async Task<(TFirst First, TSecond Second)> TogetherAsync<TFirst, TSecond>(Func<Task<TFirst>> first, Func<Task<TSecond>> second)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstTask = RunAsync(first);
        var secondTask = RunAsync(second);
        gate.SetResult();
        await Task.WhenAll(firstTask, secondTask);
        return (await firstTask, await secondTask);

        async Task<T> RunAsync<T>(Func<Task<T>> action)
        {
            await gate.Task;
            return await action();
        }
    }

    private sealed record StoredPoll(Poll Poll, Vote[] Votes, OpenTextResponse[] Responses);
    private sealed record AnswerItem(long Id, string? Answer, DateTime SubmittedAtUtc);
    private sealed record AnswerPage(IReadOnlyList<AnswerItem> Items, long? NextCursor);
}
