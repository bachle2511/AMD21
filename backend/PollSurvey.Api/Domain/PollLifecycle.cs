namespace PollSurvey.Api.Domain;

public static class PollLifecycle
{
    public static PollState Evaluate(DateTime? expiresAtUtc, DateTime? closedAtUtc, DateTime utcNow)
    {
        if (closedAtUtc is DateTime recordedClosure)
        {
            return new PollState(recordedClosure, recordedClosure == expiresAtUtc ? "expired" : "manual");
        }

        if (expiresAtUtc is DateTime expiry && utcNow >= expiry)
        {
            return new PollState(expiry, "expired");
        }

        return default;
    }

    internal static DateTime TruncateToMilliseconds(DateTime utc) =>
        utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMillisecond));
}

public readonly record struct PollState(DateTime? ClosedAtUtc, string? CloseReason)
{
    public bool IsClosed => ClosedAtUtc.HasValue;
    public string Status => IsClosed ? "closed" : "open";
}
