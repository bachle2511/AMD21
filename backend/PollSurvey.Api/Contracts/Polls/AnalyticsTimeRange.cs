using System.Globalization;

namespace PollSurvey.Api.Contracts.Polls;

public readonly record struct AnalyticsTimeRange(DateTime FromUtc, DateTime ToUtc)
{
    private static readonly TimeSpan DefaultDuration = TimeSpan.FromHours(24);
    private static readonly TimeSpan MaximumDuration = TimeSpan.FromDays(7);

    // A later partial millisecond could not be rounded up to a datetime2(3) filter bound.
    private static readonly DateTime LatestDatabaseTimestamp = new(9999, 12, 31, 23, 59, 59, 999, DateTimeKind.Utc);

    private static readonly string[] TimestampFormats =
    [
        "yyyy-MM-dd'T'HH:mmK",
        "yyyy-MM-dd'T'HH:mm:ssK",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"
    ];

    public static bool TryCreate(string? from, string? to, DateTimeOffset now, out AnalyticsTimeRange range)
    {
        range = default;
        var toUtc = now.UtcDateTime;
        if (to is not null && !TryParseUtc(to, out toUtc))
        {
            return false;
        }

        DateTime fromUtc;
        if (from is null)
        {
            if (toUtc.Ticks < DefaultDuration.Ticks)
            {
                return false;
            }

            fromUtc = toUtc - DefaultDuration;
        }
        else if (!TryParseUtc(from, out fromUtc))
        {
            return false;
        }

        if (fromUtc >= toUtc || toUtc > LatestDatabaseTimestamp || toUtc - fromUtc > MaximumDuration)
        {
            return false;
        }

        range = new AnalyticsTimeRange(fromUtc, toUtc);
        return true;
    }

    private static bool TryParseUtc(string value, out DateTime utc)
    {
        utc = default;
        var endsWithZulu = value.EndsWith('Z');
        var offsetStart = endsWithZulu ? value.Length - 1 : value.Length - 6;
        if (offsetStart is < 16 or > 27 || value[offsetStart - 1] == '.' ||
            (!endsWithZulu && (value[offsetStart] is not ('+' or '-') || value[^3] != ':')) ||
            !DateTimeOffset.TryParseExact(value, TimestampFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var timestamp))
        {
            return false;
        }

        utc = timestamp.UtcDateTime;
        return true;
    }
}
