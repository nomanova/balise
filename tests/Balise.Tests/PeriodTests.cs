using Balise.Web.Components.Shared;

namespace Balise.Tests;

public class PeriodTests
{
    [Theory]
    [InlineData("30d", "2026-11-28")]
    [InlineData("90d", "2026-09-29")]
    [InlineData("12m", "2026-01-01")]
    [InlineData("all", null)]
    [InlineData("unknown", "2026-09-29")]
    public void Starts_at(string key, string? expected)
    {
        var today = new DateOnly(2026, 12, 27);

        var (from, to) = Period.Parse(key).GetDates(today);

        Assert.Equal(expected is null ? null : DateOnly.Parse(expected), from);
        Assert.Equal(today, to);
    }
}
