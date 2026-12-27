namespace Balise.Core.Metrics;

public enum BucketSize
{
    Day,
    Week,
    Month,
}

public static class ActivityTrend
{
    public static BucketSize ChooseBucketSize(DateOnly from, DateOnly to) => (to.DayNumber - from.DayNumber + 1) switch
    {
        <= 31 => BucketSize.Day,
        <= 190 => BucketSize.Week,
        _ => BucketSize.Month,
    };

    /// <summary>Groups activity into consecutive buckets, including empty ones. Weeks start on Monday.</summary>
    public static IReadOnlyList<ActivityBucket> Build(
        IEnumerable<ActivityRow> rows, DateOnly from, DateOnly to, BucketSize size)
    {
        var byBucket = rows.ToLookup(r => StartOf(r.Date, size));
        var buckets = new List<ActivityBucket>();
        for (var start = StartOf(from, size); start <= to; start = Next(start, size))
        {
            buckets.Add(new ActivityBucket(start, ActivityTotals.From(byBucket[start].ToList())));
        }

        return buckets;
    }

    private static DateOnly StartOf(DateOnly date, BucketSize size) => size switch
    {
        BucketSize.Day => date,
        BucketSize.Week => date.AddDays(-(((int)date.DayOfWeek + 6) % 7)),
        BucketSize.Month => new DateOnly(date.Year, date.Month, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(size)),
    };

    private static DateOnly Next(DateOnly start, BucketSize size) => size switch
    {
        BucketSize.Day => start.AddDays(1),
        BucketSize.Week => start.AddDays(7),
        BucketSize.Month => start.AddMonths(1),
        _ => throw new ArgumentOutOfRangeException(nameof(size)),
    };
}
