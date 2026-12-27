namespace Balise.Core.Metrics;

/// <summary>
/// Non-merge commits by one contributor in one repository on one date. A contributor with linked identities can
/// have several rows for the same repository and date.
/// </summary>
public sealed record ActivityRow(
    DateOnly Date, int RepositoryId, int ContributorId, int Commits, long LinesAdded, long LinesRemoved);

/// <param name="ActiveDays">Distinct dates with at least one commit.</param>
public sealed record ActivityTotals(
    int Commits, long LinesAdded, long LinesRemoved, int ActiveContributors, int ActiveDays)
{
    public static ActivityTotals From(IReadOnlyCollection<ActivityRow> rows) => new(
        rows.Sum(r => r.Commits),
        rows.Sum(r => r.LinesAdded),
        rows.Sum(r => r.LinesRemoved),
        rows.Select(r => r.ContributorId).Distinct().Count(),
        rows.Select(r => r.Date).Distinct().Count());
}

public sealed record ActivityBucket(DateOnly Start, ActivityTotals Totals);

public sealed record ActivityBreakdown(int Id, string Name, string? Detail, DateOnly LastActive, ActivityTotals Totals);

/// <summary>All activity figures for one selection of repositories, contributors and dates.</summary>
public sealed record ActivityReport(
    ActivityTotals Totals,
    BucketSize BucketSize,
    IReadOnlyList<ActivityBucket> Trend,
    IReadOnlyList<ActivityBreakdown> Contributors,
    IReadOnlyList<ActivityBreakdown> Repositories);
