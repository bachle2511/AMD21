using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;
using static PollSurvey.IntegrationTests.PollSignalRTestClient;

namespace PollSurvey.IntegrationTests;

public sealed class FrontendCompatibilityTests(FrontendCompatibilityApiFactory factory)
    : IClassFixture<FrontendCompatibilityApiFactory>
{
    private const string Question = "Which feature should we build next?";

    [Fact]
    public async Task PollPulseCreateVoteResultsAndCloseUseTheFrontendContract()
    {
        using var creator = factory.NewSession();
        using var createdResponse = await creator.PostAsJsonAsync("/api/polls", new
        {
            question = Question,
            questionType = "MultipleChoice",
            options = new[] { "Live charts", "Export", "Themes" },
            expiresInMinutes = (int?)null,
            allowQa = true
        });
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var created = await ReadAsync(createdResponse);
        var code = created.GetProperty("code").GetString()!;
        var secret = created.GetProperty("creatorSecret").GetString()!;
        Assert.Equal($"/poll/{code}", created.GetProperty("sharePath").GetString());
        Assert.Equal(Question, created.GetProperty("question").GetString());

        using var detailResponse = await creator.GetAsync($"/api/polls/{code}");
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        var detail = await ReadAsync(detailResponse);
        Assert.Equal("MultipleChoice", detail.GetProperty("questionType").GetString());
        Assert.Equal(3, detail.GetProperty("options").GetArrayLength());
        Assert.False(detail.GetProperty("isExpired").GetBoolean());

        using var voter = factory.NewSession();
        using var voteResponse = await voter.PostAsJsonAsync($"/api/polls/{code}/vote", new
        {
            optionIndex = 1,
            textResponse = (string?)null,
            voterToken = "integration-voter-0001"
        });
        Assert.Equal(HttpStatusCode.OK, voteResponse.StatusCode);
        var voted = await ReadAsync(voteResponse);
        Assert.Equal(1, voted.GetProperty("totalVotes").GetInt32());
        Assert.Equal("Export", voted.GetProperty("optionResults")[1].GetProperty("label").GetString());
        Assert.Equal(1, voted.GetProperty("optionResults")[1].GetProperty("count").GetInt32());

        using var duplicate = await voter.PostAsJsonAsync($"/api/polls/{code}/vote", new
        {
            optionIndex = 0,
            textResponse = (string?)null,
            voterToken = "integration-voter-0001"
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var duplicateError = await ReadAsync(duplicate);
        Assert.False(string.IsNullOrWhiteSpace(duplicateError.GetProperty("error").GetString()));

        using var publicResultsResponse = await voter.GetAsync($"/api/polls/{code}/results");
        var publicResults = await ReadAsync(publicResultsResponse);
        Assert.Equal(JsonValueKind.Null, publicResults.GetProperty("analytics").ValueKind);
        Assert.False(publicResults.GetProperty("allowQa").GetBoolean());

        using var creatorResultsResponse = await creator.GetAsync($"/api/polls/{code}/results");
        var creatorResults = await ReadAsync(creatorResultsResponse);
        Assert.Equal(JsonValueKind.Object, creatorResults.GetProperty("analytics").ValueKind);

        using var wrongClose = await voter.PostAsJsonAsync($"/api/polls/{code}/close", new
        {
            creatorSecret = "not-the-secret"
        });
        Assert.Equal(HttpStatusCode.Forbidden, wrongClose.StatusCode);

        using var close = await creator.PostAsJsonAsync($"/api/polls/{code}/close", new
        {
            creatorSecret = secret
        });
        Assert.Equal(HttpStatusCode.OK, close.StatusCode);
        var closed = await ReadAsync(close);
        Assert.Equal("Closed", closed.GetProperty("status").GetString());
    }

    [Fact]
    public async Task OpenTextAnswersAreReturnedOnlyToTheCreator()
    {
        using var creator = factory.NewSession();
        using var create = await creator.PostAsJsonAsync("/api/polls", new
        {
            question = "What should we improve?",
            questionType = "OpenText",
            expiresInMinutes = (int?)null,
            allowQa = false
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await ReadAsync(create);
        var code = created.GetProperty("code").GetString()!;

        using var voter = factory.NewSession();
        using var submit = await voter.PostAsJsonAsync($"/api/polls/{code}/vote", new
        {
            optionIndex = (int?)null,
            textResponse = "Please improve keyboard navigation.",
            voterToken = "open-text-voter-0001"
        });
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);

        using var publicResponse = await voter.GetAsync($"/api/polls/{code}/results");
        var publicResults = await ReadAsync(publicResponse);
        Assert.Empty(publicResults.GetProperty("textResponses").EnumerateArray());

        using var privateResponse = await creator.GetAsync($"/api/polls/{code}/results");
        var privateResults = await ReadAsync(privateResponse);
        var answer = Assert.Single(privateResults.GetProperty("textResponses").EnumerateArray());
        Assert.Equal("Please improve keyboard navigation.", answer.GetProperty("text").GetString());
    }


    [Fact]
    public async Task SingularPollHubSendsPrivateAnalyticsOnlyToCreatorConnection()
    {
        using var creator = factory.NewSession();
        using var create = await creator.PostAsJsonAsync("/api/polls", new
        {
            question = "Which feature?",
            questionType = "MultipleChoice",
            options = new[] { "Charts", "Export" },
            allowQa = false
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await ReadAsync(create);
        var code = created.GetProperty("code").GetString()!;
        var creatorCookie = Assert.Single(create.Headers.GetValues("Set-Cookie"))
            .Split(';', 2)[0];

        var (creatorHub, creatorUpdates) = Listen(
            factory, PollApiFactory.Origin, hubPath: "/hubs/poll", cookieHeader: creatorCookie);
        var (publicHub, publicUpdates) = Listen(
            factory, PollApiFactory.Origin, hubPath: "/hubs/poll");
        await using var creatorConnection = creatorHub;
        await using var publicConnection = publicHub;
        await Task.WhenAll(
            StartAndJoinAsync(creatorConnection, code),
            StartAndJoinAsync(publicConnection, code));

        using var voter = factory.NewSession();
        using var vote = await voter.PostAsJsonAsync($"/api/polls/{code}/vote", new
        {
            optionIndex = 0,
            voterToken = "signalr-public-voter-01"
        });
        Assert.Equal(HttpStatusCode.OK, vote.StatusCode);

        var creatorPayload = await NextUpdateAsync(creatorUpdates);
        var publicPayload = await NextUpdateAsync(publicUpdates);
        Assert.Equal("MultipleChoice", creatorPayload.GetProperty("questionType").GetString());
        Assert.Equal(JsonValueKind.Object, creatorPayload.GetProperty("analytics").ValueKind);
        Assert.Equal(JsonValueKind.Null, publicPayload.GetProperty("analytics").ValueKind);
        Assert.Equal(1, creatorPayload.GetProperty("optionResults")[0].GetProperty("count").GetInt32());
        Assert.Equal(1, publicPayload.GetProperty("optionResults")[0].GetProperty("count").GetInt32());
    }

    [Theory]
    [InlineData("MultipleChoice", new[] { "Alpha", "Beta", "Gamma" }, new[] { "Alpha", "Beta", "Gamma" })]
    [InlineData("YesNo", null, new[] { "Yes", "No" })]
    [InlineData("Rating", null, new[] { "1", "2", "3", "4", "5" })]
    [InlineData("OpenText", null, new string[0])]
    public async Task PollDetailReturnsOptionsAsPlainStringsInIndexOrder(
        string questionType, string[]? requestOptions, string[] expectedOptions)
    {
        using var creator = factory.NewSession();
        using var create = await creator.PostAsJsonAsync("/api/polls", new
        {
            question = $"Options contract for {questionType}?",
            questionType,
            options = requestOptions,
            allowQa = false
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var code = (await ReadAsync(create)).GetProperty("code").GetString()!;

        using var detailResponse = await creator.GetAsync($"/api/polls/{code}");
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        var detail = await ReadAsync(detailResponse);
        Assert.Equal(questionType, detail.GetProperty("questionType").GetString());

        // React renders {option} directly, so every element must be a JSON string.
        var options = detail.GetProperty("options");
        Assert.Equal(JsonValueKind.Array, options.ValueKind);
        Assert.All(options.EnumerateArray(), option => Assert.Equal(JsonValueKind.String, option.ValueKind));
        Assert.Equal(expectedOptions, options.EnumerateArray().Select(option => option.GetString()!).ToArray());
        Assert.Equal(0, detail.GetProperty("totalVotes").GetInt64());
    }

    [Fact]
    public async Task PollDetailOptionIndexMatchesTheVotedOptionAndCountsTotalVotes()
    {
        using var creator = factory.NewSession();
        using var create = await creator.PostAsJsonAsync("/api/polls", new
        {
            question = "Which option index is Beta?",
            questionType = "MultipleChoice",
            options = new[] { "Alpha", "Beta" },
            allowQa = false
        });
        var code = (await ReadAsync(create)).GetProperty("code").GetString()!;

        using var detailBefore = await creator.GetAsync($"/api/polls/{code}");
        var betaIndex = (await ReadAsync(detailBefore)).GetProperty("options").EnumerateArray()
            .Select((option, index) => (Text: option.GetString(), Index: index))
            .Single(item => item.Text == "Beta").Index;

        using var voter = factory.NewSession();
        using var vote = await voter.PostAsJsonAsync($"/api/polls/{code}/vote", new
        {
            optionIndex = betaIndex,
            voterToken = "options-index-voter-01"
        });
        Assert.Equal(HttpStatusCode.OK, vote.StatusCode);
        var voted = await ReadAsync(vote);
        Assert.Equal("Beta", voted.GetProperty("optionResults")[betaIndex].GetProperty("label").GetString());
        Assert.Equal(1, voted.GetProperty("optionResults")[betaIndex].GetProperty("count").GetInt32());

        using var detailAfter = await voter.GetAsync($"/api/polls/{code}");
        Assert.Equal(1, (await ReadAsync(detailAfter)).GetProperty("totalVotes").GetInt64());

        // The creator dashboard receives the leading option's per-minute series.
        using var creatorResults = await creator.GetAsync($"/api/polls/{code}/results");
        var analytics = (await ReadAsync(creatorResults)).GetProperty("analytics");
        Assert.Equal("Beta", analytics.GetProperty("topOptionTrend").GetProperty("label").GetString());
        var trend = analytics.GetProperty("topOptionTimeline");
        Assert.Equal(JsonValueKind.Array, trend.ValueKind);
        Assert.Equal(1, trend.EnumerateArray().Sum(point => point.GetProperty("votes").GetInt64()));
    }

    [Fact]
    public async Task OptionImagesAreStoredAndReturnedInOptionOrder()
    {
        using var creator = factory.NewSession();
        var blueImage = await TestImages.UploadPngAsync(creator);
        using var createdResponse = await creator.PostAsJsonAsync("/api/polls", new
        {
            question = "Which logo do you prefer?",
            questionType = "MultipleChoice",
            options = new[] { "Blue", "Green" },
            optionImages = new string?[] { blueImage, null },
            expiresInMinutes = (int?)null,
            allowQa = false
        });
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var code = (await ReadAsync(createdResponse)).GetProperty("code").GetString()!;

        using var detailResponse = await creator.GetAsync($"/api/polls/{code}");
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        var images = (await ReadAsync(detailResponse)).GetProperty("optionImages");
        Assert.Equal(2, images.GetArrayLength());
        Assert.Equal(blueImage, images[0].GetString());
        Assert.Equal(JsonValueKind.Null, images[1].ValueKind);
    }

    [Fact]
    public async Task YesNoPollAcceptsOneImagePerFixedOption()
    {
        using var creator = factory.NewSession();
        var yesImage = await TestImages.UploadPngAsync(creator);
        var noImage = await TestImages.UploadPngAsync(creator);
        using var createdResponse = await creator.PostAsJsonAsync("/api/polls", new
        {
            question = "Should we add dark mode?",
            questionType = "YesNo",
            optionImages = new[] { yesImage, noImage },
            expiresInMinutes = (int?)null,
            allowQa = false
        });
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var code = (await ReadAsync(createdResponse)).GetProperty("code").GetString()!;

        using var detailResponse = await creator.GetAsync($"/api/polls/{code}");
        var detail = await ReadAsync(detailResponse);
        Assert.Equal("Yes", detail.GetProperty("options")[0].GetString());
        Assert.Equal(yesImage, detail.GetProperty("optionImages")[0].GetString());
        Assert.Equal(noImage, detail.GetProperty("optionImages")[1].GetString());
    }

    [Theory]
    [InlineData("MultipleChoice", "https://example.com/a.png")]
    [InlineData("MultipleChoice", "http://example.com/a.png")]
    [InlineData("MultipleChoice", "not-a-link")]
    [InlineData("MultipleChoice", "/api/polls/images/not-a-guid")]
    [InlineData("Rating", "/api/polls/images/00000000-0000-0000-0000-000000000000")]
    public async Task InvalidOptionImagesAreRejected(string questionType, string imageUrl)
    {
        using var creator = factory.NewSession();
        var isChoice = questionType == "MultipleChoice";
        using var response = await creator.PostAsJsonAsync("/api/polls", new
        {
            question = "Pick one",
            questionType,
            options = isChoice ? new[] { "A", "B" } : null,
            optionImages = isChoice ? new[] { imageUrl, imageUrl } : new[] { imageUrl },
            expiresInMinutes = (int?)null,
            allowQa = false
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        response.Content.ReadFromJsonAsync<JsonElement>();
}

public sealed class FrontendCompatibilityApiFactory : PollApiFactory
{
    public const string FrontendOrigin = "http://localhost:62520";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["FrontendCompatibility:AllowedOrigins:0"] = FrontendOrigin
            }));
    }
}
