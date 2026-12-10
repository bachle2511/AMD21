using PollSurvey.Api.Domain;
using Xunit;

namespace PollSurvey.UnitTests;

public sealed class PollLifecycleTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void PollIsOpenBeforeItsExpiry()
    {
        var state = PollLifecycle.Evaluate(Now.AddMilliseconds(1), null, Now);

        Assert.False(state.IsClosed);
        Assert.Equal("open", state.Status);
        Assert.Null(state.ClosedAtUtc);
        Assert.Null(state.CloseReason);
    }

    [Fact]
    public void CreatorClosureUsesItsStoredUtcTimestamp()
    {
        var closed = Now.AddMinutes(-1);
        var state = PollLifecycle.Evaluate(Now.AddHours(1), closed, Now);

        Assert.True(state.IsClosed);
        Assert.Equal("closed", state.Status);
        Assert.Equal(closed, state.ClosedAtUtc);
        Assert.Equal("manual", state.CloseReason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void PollIsClosedAtAndAfterTheExpiryBoundary(int offsetMilliseconds)
    {
        var expiry = Now.AddMilliseconds(offsetMilliseconds);
        var state = PollLifecycle.Evaluate(expiry, null, Now);

        Assert.True(state.IsClosed);
        Assert.Equal("closed", state.Status);
        Assert.Equal(expiry, state.ClosedAtUtc);
        Assert.Equal("expired", state.CloseReason);
    }
}
