using Microsoft.EntityFrameworkCore;
using Shunt.Core.Entities;
using Shunt.Core.Metrics;

namespace Shunt.Data.Metrics;

/// <param name="From">The first date to include, or null for all history.</param>
public sealed record ActivityFilter(
    DateOnly? From, DateOnly To, int? RepositoryId = null, int? ContributorId = null);

public sealed class ActivityService(IDbContextFactory<ShuntDbContext> contextFactory)
{
    public async Task<ActivityReport> GetReportAsync(
        ActivityFilter filter, CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var commits = context.Commits.Where(c => !c.IsMerge && c.AuthorDate <= filter.To);
        if (filter.From is { } firstDate)
        {
            commits = commits.Where(c => c.AuthorDate >= firstDate);
        }

        if (filter.RepositoryId is { } repositoryId)
        {
            commits = commits.Where(c => c.RepositoryId == repositoryId);
        }

        if (filter.ContributorId is { } contributorId)
        {
            commits = commits.Where(c => c.ContributorId == contributorId);
        }

        // One row per contributor, repository and date is small enough to derive every figure in memory.
        var rows = await commits
            .GroupBy(c => new { c.AuthorDate, c.RepositoryId, c.ContributorId })
            .Select(g => new ActivityRow(
                g.Key.AuthorDate,
                g.Key.RepositoryId,
                g.Key.ContributorId,
                g.Count(),
                g.Sum(c => (long)c.LinesAdded),
                g.Sum(c => (long)c.LinesRemoved)))
            .ToListAsync(cancellationToken);

        var contributors = await context.Contributors.AsNoTracking().ToDictionaryAsync(c => c.Id, cancellationToken);
        var repositories = await context.Repositories.AsNoTracking()
            .Select(r => new { r.Id, r.Name })
            .ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);

        var from = filter.From ?? (rows.Count > 0 ? rows.Min(r => r.Date) : filter.To);
        var bucketSize = ActivityTrend.ChooseBucketSize(from, filter.To);
        return new ActivityReport(
            ActivityTotals.From(rows),
            bucketSize,
            ActivityTrend.Build(rows, from, filter.To, bucketSize),
            Break(rows, r => r.ContributorId, id => contributors.TryGetValue(id, out var c) ? (c.Name, c.Email) : null),
            Break(rows, r => r.RepositoryId, id => repositories.TryGetValue(id, out var name) ? (name, null) : null));
    }

    public async Task<Contributor?> FindContributorAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.Contributors.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
    }

    private static List<ActivityBreakdown> Break(
        IEnumerable<ActivityRow> rows, Func<ActivityRow, int> key, Func<int, (string Name, string? Detail)?> describe) =>
        rows.GroupBy(key)
            .Select(group =>
            {
                // A sync can remove a contributor or repository between the queries.
                var (name, detail) = describe(group.Key) ?? ("Unknown", null);
                return new ActivityBreakdown(
                    group.Key, name, detail, group.Max(r => r.Date), ActivityTotals.From(group.ToList()));
            })
            .OrderByDescending(b => b.Totals.Commits)
            .ThenBy(b => b.Name)
            .ToList();
}
