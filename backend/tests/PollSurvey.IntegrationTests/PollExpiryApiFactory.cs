namespace PollSurvey.IntegrationTests;

public sealed class PollExpiryApiFactory : PollApiFactory
{
    public static DateTimeOffset InitialUtc { get; } = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public PollExpiryApiFactory() : this(new ExpiryTestClock(InitialUtc))
    {
    }

    private PollExpiryApiFactory(ExpiryTestClock clock) : base(clock) => Clock = clock;

    public ExpiryTestClock Clock { get; }
}

public sealed class ExpiryTestClock(DateTimeOffset initialUtc) : TimeProvider
{
    private long _utcTicks = initialUtc.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    public void SetUtcNow(DateTimeOffset utc) => Interlocked.Exchange(ref _utcTicks, utc.UtcTicks);
}
