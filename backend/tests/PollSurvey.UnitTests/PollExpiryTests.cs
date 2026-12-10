using System.Text.Json;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Domain;
using PollSurvey.Api.Services;
using Xunit;

namespace PollSurvey.UnitTests;

public sealed class PollExpiryTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void AllowsCreationWithoutAnExpiry()
    {
        Assert.Empty(PollValidator.Validate(CreateRequest(null), Now));
    }

    [Fact]
    public void AllowsFutureExpirySpecifiedWithANonUtcOffset()
    {
        var expiry = new DateTimeOffset(Now.AddMinutes(1)).ToOffset(TimeSpan.FromHours(7));

        Assert.Empty(PollValidator.Validate(CreateRequest(expiry), Now));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void RejectsAnExpiryThatIsNotFutureAtDatabasePrecision(int offsetTicks)
    {
        var expiry = new DateTimeOffset(Now.AddTicks(offsetTicks));

        Assert.Contains("expiresAtUtc", PollValidator.Validate(CreateRequest(expiry), Now).Keys);
    }

    [Fact]
    public void AllowsTheNextRepresentableMillisecond()
    {
        var expiry = new DateTimeOffset(Now.AddMilliseconds(1));

        Assert.Empty(PollValidator.Validate(CreateRequest(expiry), Now));
    }

    [Theory]
    [InlineData("2026-12-08T16:01:00+07:00")]
    [InlineData("2026-12-08T09:01:00Z")]
    public void ReadsIso8601WithAnExplicitOffset(string value)
    {
        var request = ReadExpiry(value);

        Assert.Equal(Now.AddMinutes(1), request.ExpiresAtUtc?.UtcDateTime);
    }

    [Theory]
    [InlineData("2026-12-08T09:01:00")]
    [InlineData("2026-12-08")]
    [InlineData("not-a-time")]
    public void RejectsAmbiguousOrMalformedExpiryJson(string value)
    {
        Assert.Throws<JsonException>(() => ReadExpiry(value));
    }

    [Fact]
    public void FinalizedExpiryKeepsItsOriginalReasonAndTimestamp()
    {
        var state = PollLifecycle.Evaluate(Now, Now, Now.AddHours(1));

        Assert.True(state.IsClosed);
        Assert.Equal(Now, state.ClosedAtUtc);
        Assert.Equal("expired", state.CloseReason);
    }

    [Fact]
    public void ManualClosureBeforeExpiryRemainsManualAfterTheDeadline()
    {
        var manuallyClosed = Now.AddMilliseconds(-1);
        var state = PollLifecycle.Evaluate(Now, manuallyClosed, Now.AddHours(1));

        Assert.Equal(manuallyClosed, state.ClosedAtUtc);
        Assert.Equal("manual", state.CloseReason);
    }

    [Fact]
    public void PollWithoutDeadlineRemainsOpenAsTimeAdvances()
    {
        Assert.False(PollLifecycle.Evaluate(null, null, Now.AddYears(1)).IsClosed);
    }

    private static CreatePollRequest CreateRequest(DateTimeOffset? expiry) => new()
    {
        Question = "Which day?",
        Options = ["Friday", "Saturday"],
        ExpiresAtUtc = expiry
    };

    private static CreatePollRequest ReadExpiry(string value) => JsonSerializer.Deserialize<CreatePollRequest>(
        $$"""{"expiresAtUtc":"{{value}}"}""", JsonSerializerOptions.Web)!;
}
