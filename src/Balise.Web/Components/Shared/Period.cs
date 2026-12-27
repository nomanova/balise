namespace Balise.Web.Components.Shared;

/// <summary>
/// A selectable period, ending today. Twelve months are whole calendar months, the current one included, so that
/// a monthly chart has no partial first month. The key is used in the query string and in local storage.
/// </summary>
public sealed record Period(string Key, string Label, Func<DateOnly, DateOnly>? GetStart)
{
    public static readonly IReadOnlyList<Period> All =
    [
        new("30d", "Last 30 days", today => today.AddDays(-29)),
        new("90d", "Last 90 days", today => today.AddDays(-89)),
        new("12m", "Last 12 months", today => new DateOnly(today.Year, today.Month, 1).AddMonths(-11)),
        new("all", "All time", null),
    ];

    public static Period Default => All[1];

    public static Period? Find(string? key) => All.FirstOrDefault(p => p.Key == key);

    public static Period Parse(string? key) => Find(key) ?? Default;

    /// <summary>The first and last date of the period. There is no first date for all history.</summary>
    public (DateOnly? From, DateOnly To) GetDates(DateOnly today) => (GetStart?.Invoke(today), today);
}
