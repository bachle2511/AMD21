using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Hubs;
using PollSurvey.Api.Services;
using Xunit;

namespace PollSurvey.UnitTests;

public sealed class PollResultsNotifierTests
{
    [Fact]
    public async Task PublishesTheSnapshotToTheCanonicalPollGroup()
    {
        var hub = new RecordingHub();
        var notifier = new PollResultsNotifier(hub, new RecordingLogger());
        var snapshot = CreateSnapshot("7K3m9Q2b");

        await notifier.PublishAsync(snapshot);

        Assert.Equal("poll:7K3M9Q2B", hub.GroupName);
        Assert.Equal("ResultsUpdated", hub.Method);
        Assert.Same(snapshot, Assert.Single(hub.Arguments!));
    }

    [Fact]
    public async Task SwallowsTransportFailureWithoutLoggingTheExceptionMessage()
    {
        const string privateDetail = "private transport detail";
        var hub = new RecordingHub(Task.FromException(new InvalidOperationException(privateDetail)));
        var logger = new RecordingLogger();
        var notifier = new PollResultsNotifier(hub, logger);

        await notifier.PublishAsync(CreateSnapshot());

        Assert.Equal(LogLevel.Warning, logger.Level);
        Assert.Contains("7K3M9Q2B", logger.Message);
        Assert.Contains("revision 5", logger.Message);
        Assert.Contains(nameof(InvalidOperationException), logger.Message);
        Assert.DoesNotContain(privateDetail, logger.Message);
        Assert.Null(logger.Exception);
    }

    [Fact]
    public async Task StopsWaitingForATransportThatDoesNotObserveCancellation()
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hub = new RecordingHub(pending.Task);
        var logger = new RecordingLogger();
        var notifier = new PollResultsNotifier(hub, logger);
        try
        {
            await notifier.PublishAsync(CreateSnapshot()).WaitAsync(
                TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);

            Assert.True(hub.SendToken.IsCancellationRequested);
            Assert.Equal(LogLevel.Warning, logger.Level);
        }
        finally
        {
            pending.TrySetResult();
        }
    }

    private static PollResultsResponse CreateSnapshot(string code = "7K3M9Q2B") => new(
        code, "open", null, null, null, 5, 1,
        [new PollOptionResultResponse(1, "Friday", 1, 100m)]);

    private sealed class RecordingHub(Task? sendResult = null) : IHubContext<PollResultsHub>, IHubClients, IClientProxy
    {
        public string? GroupName { get; private set; }
        public string? Method { get; private set; }
        public object?[]? Arguments { get; private set; }
        public CancellationToken SendToken { get; private set; }

        IHubClients IHubContext<PollResultsHub>.Clients => this;
        IGroupManager IHubContext<PollResultsHub>.Groups => throw new NotSupportedException();

        public IClientProxy Group(string groupName)
        {
            GroupName = groupName;
            return this;
        }

        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            Method = method;
            Arguments = args;
            SendToken = cancellationToken;
            return sendResult ?? Task.CompletedTask;
        }

        public IClientProxy All => throw new NotSupportedException();
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IClientProxy Client(string connectionId) => throw new NotSupportedException();
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();
        public IClientProxy User(string userId) => throw new NotSupportedException();
        public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
    }

    private sealed class RecordingLogger : ILogger<PollResultsNotifier>
    {
        public LogLevel? Level { get; private set; }
        public string Message { get; private set; } = string.Empty;
        public Exception? Exception { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Level = logLevel;
            Message = formatter(state, exception);
            Exception = exception;
        }
    }
}
