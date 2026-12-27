using Balise.Core.Metrics;
using Microsoft.EntityFrameworkCore;

namespace Balise.Data.Metrics;

/// <param name="From">The first date to include, or null for all history.</param>
/// <param name="ContributorId">A primary contributor. Includes the commits of identities linked to it.</param>
/// <param name="ProjectId">Includes only the commits in the repositories of this project.</param>
public sealed record ActivityFilter(
    DateOnly? From, DateOnly To, int? RepositoryId = null, int? ContributorId = null, int? ProjectId = null);

public sealed class ActivityService(IDbContextFactory<BaliseDbContext> contextFactory)
{
    public async Task<ActivityReport> GetReportAsync(
        ActivityFilter filter, CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var excludedIds = context.Contributors
            .Where(c => context.Contributors.Any(p => p.Id == (c.PrimaryContributorId ?? c.Id) && p.IsExcluded))
            .Select(c => c.Id);
        var commits = context.Commits
            .Where(c => !c.IsMerge && c.AuthorDate <= filter.To && !excludedIds.Contains(c.ContributorId));
        if (filter.From is { } firstDate)
        {
            commits = commits.Where(c => c.AuthorDate >= firstDate);
        }

        if (filter.ProjectId is { } projectId)
        {
            var repositoryIds = context.Projects
                .Where(p => p.Id == projectId)
                .SelectMany(p => p.Repositories)
                .Select(r => r.Id);
            commits = commits.Where(c => repositoryIds.Contains(c.RepositoryId));
        }

        if (filter.RepositoryId is { } repositoryId)
        {
            commits = commits.Where(c => c.RepositoryId == repositoryId);
        }

        if (filter.ContributorId is { } contributorId)
        {
            var identityIds = context.Contributors
                .Where(c => c.Id == contributorId || c.PrimaryContributorId == contributorId)
                .Select(c => c.Id);
            commits = commits.Where(c => identityIds.Contains(c.ContributorId));
        }

        // One row per identity, repository and date is small enough to derive every figure in memory.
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

        // From here on, linked identities count as their primary contributor.
        rows = rows
            .Select(r => contributors.TryGetValue(r.ContributorId, out var c) && c.PrimaryContributorId is { } primaryId
                ? r with { ContributorId = primaryId }
                : r)
            .ToList();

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
