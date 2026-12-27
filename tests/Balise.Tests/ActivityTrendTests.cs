using Balise.Core.Metrics;

namespace Balise.Tests;

public class ActivityTrendTests
{
    [Fact]
    public void Weeks_start_on_monday_and_include_empty_weeks()
    {
        ActivityRow[] rows =
        [
            new(new DateOnly(2026, 3, 1), 1, 1, 2, 10, 1), // Sunday
            new(new DateOnly(2026, 3, 2), 1, 1, 1, 5, 0), // Monday
            new(new DateOnly(2026, 3, 17), 1, 2, 1, 5, 0),
        ];

        var buckets = ActivityTrend.Build(rows, new DateOnly(2026, 2, 28), new DateOnly(2026, 3, 18), BucketSize.Week);

        Assert.Equal(
            [new DateOnly(2026, 2, 23), new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 9), new DateOnly(2026, 3, 16)],
            buckets.Select(b => b.Start));
        Assert.Equal([2, 1, 0, 1], buckets.Select(b => b.Totals.Commits));
    }

    [Fact]
    public void Months_cross_the_year_boundary()
    {
        var buckets = ActivityTrend.Build([], new DateOnly(2025, 12, 31), new DateOnly(2026, 2, 1), BucketSize.Month);

        Assert.Equal([12, 1, 2], buckets.Select(b => b.Start.Month));
    }

    [Theory]
    [InlineData(30, BucketSize.Day)]
    [InlineData(90, BucketSize.Week)]
    [InlineData(365, BucketSize.Month)]
    public void Bucket_size_follows_the_period(int days, BucketSize expected)
    {
        var to = new DateOnly(2026, 6, 30);

        Assert.Equal(expected, ActivityTrend.ChooseBucketSize(to.AddDays(1 - days), to));
    }
}
