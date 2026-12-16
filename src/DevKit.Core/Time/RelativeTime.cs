namespace DevKit.Core.Time;

/// <summary>Describes durations, and times relative to now, in whole units such as <c>3 hours</c> or <c>2 days</c>.</summary>
internal static class RelativeTime
{
    /// <summary>Formats a positive duration in whole units, such as <c>1 second</c>, <c>90 minutes</c> or <c>8 years</c>.</summary>
    /// <remarks>
    /// Each unit is used until there are two of the next one, so the value is never truncated by more than a third.
    /// A year is 365 days.
    /// </remarks>
    public static string FormatDuration(TimeSpan duration) => duration switch
    {
        { TotalSeconds: < 120 } => Quantity((long)duration.TotalSeconds, "second"),
        { TotalMinutes: < 120 } => Quantity((long)duration.TotalMinutes, "minute"),
        { TotalHours: < 48 } => Quantity((long)duration.TotalHours, "hour"),
        { TotalDays: < 730 } => Quantity((long)duration.TotalDays, "day"),
        _ => Quantity((long)(duration.TotalDays / 365), "year"),
    };

    /// <summary>
    /// Describes <paramref name="time"/> relative to <paramref name="now"/>: <c>now</c> when they are less than a
    /// second apart, otherwise <c>3 hours ago</c> or <c>in 2 days</c> (see <see cref="FormatDuration"/>).
    /// </summary>
    public static string Describe(DateTimeOffset time, DateTimeOffset now)
    {
        var fromNow = time - now;
        var duration = fromNow.Duration();
        if (duration < TimeSpan.FromSeconds(1))
        {
            return "now";
        }

        var amount = FormatDuration(duration);
        return fromNow < TimeSpan.Zero ? $"{amount} ago" : $"in {amount}";
    }

    private static string Quantity(long count, string unit) => count == 1 ? $"1 {unit}" : $"{count} {unit}s";
}
