using Balise.Core.Entities;
using Balise.Core.Issues;
using Balise.Core.Metrics;
using Microsoft.EntityFrameworkCore;

namespace Balise.Data.Metrics;

public sealed class CycleTimeService(IDbContextFactory<BaliseDbContext> contextFactory)
{
    /// <summary>
    /// Reports on the pull requests merged in a period, by UTC date. Pull requests by bots and excluded contributors
    /// do not count, and neither do their reviews or those by the author.
    /// </summary>
    /// <param name="from">The first date to include, or null for all history.</param>
    public async Task<CycleTimeReport> GetReportAsync(
        DateOnly? from, DateOnly to, int? repositoryId = null, int? projectId = null,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var end = StartOf(to.AddDays(1));
        var merged = context.PullRequests.AsNoTracking()
            .Where(p => p.State == PullRequestState.Merged && p.MergedAt < end);

        // An older pull request is imported when it was updated later, such as by a comment. Others merged around the
        // same time are missing, so it would misrepresent that time.
        merged = merged.Where(p => p.Repository!.PullRequestsSyncedFrom == null
            || p.MergedAt >= p.Repository.PullRequestsSyncedFrom);
        if (from is { } firstDate)
        {
            var start = StartOf(firstDate);
            merged = merged.Where(p => p.MergedAt >= start);
        }

        if (projectId is not null)
        {
            var repositoryIds = context.Projects
                .Where(p => p.Id == projectId)
                .SelectMany(p => p.Repositories)
                .Select(r => r.Id);
            merged = merged.Where(p => repositoryIds.Contains(p.RepositoryId));
        }

        if (repositoryId is not null)
        {
            merged = merged.Where(p => p.RepositoryId == repositoryId);
        }

        var people = await LoadPeopleAsync(context, cancellationToken);
        var workStarts = await LoadWorkStartsAsync(context, cancellationToken);
        var pullRequests = await merged
            .Include(p => p.Reviews)
            .Include(p => p.Repository)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
        var items = pullRequests
            .Where(p => p.AuthorId is null || people.ContainsKey(p.AuthorId.Value))
            .Select(p => Describe(p, people, workStarts))
            .OrderByDescending(p => p.Time.Total)
            .ThenBy(p => p.Id)
            .ToList();

        var firstMerge = items.Count > 0 ? items.Min(GetDate) : to;
        var bucketSize = ActivityTrend.ChooseBucketSize(from ?? firstMerge, to);
        var byBucket = items.ToLookup(p => ActivityTrend.StartOf(GetDate(p), bucketSize), p => p.Time.Total);
        return new CycleTimeReport(
            items.Count,
            items.Count(p => !p.IsReviewed),
            DurationSummary.From(items.Select(p => (TimeSpan?)p.Time.Total)),
            DurationSummary.From(items.Select(p => p.Time.ToPullRequest)),
            DurationSummary.From(items.Select(p => p.Time.ToFirstResponse)),
            DurationSummary.From(items.Select(p => p.Time.ToLastApproval)),
            DurationSummary.From(items.Select(p => p.Time.ToMerge)),
            DurationSummary.From(items.Select(p => p.Time.FromWorkStart)),
            workStarts is not null,
            bucketSize,
            ActivityTrend.ListStarts(from ?? firstMerge, to, bucketSize)
                .Select(start => new CycleTimeBucket(
                    start,
                    byBucket[start].Count(),
                    DurationSummary.From(byBucket[start].Select(t => (TimeSpan?)t))?.Median))
                .ToList(),
            items);
    }

    /// <summary>
    /// Maps every account that counts to a person. Accounts of the same person, through linked identities, have the
    /// same value.
    /// </summary>
    private static async Task<Dictionary<int, (bool IsContributor, int Id)>> LoadPeopleAsync(
        BaliseDbContext context, CancellationToken cancellationToken)
    {
        var accounts = await context.ProviderAccounts
            .Where(a => !a.IsBot)
            .Select(a => new
            {
                a.Id,
                PrimaryId = a.ContributorId == null ? null : a.Contributor!.PrimaryContributorId ?? a.ContributorId,
            })
            .ToListAsync(cancellationToken);
        var excludedIds = await context.Contributors
            .Where(c => c.PrimaryContributorId == null && c.IsExcluded)
            .Select(c => c.Id)
            .ToHashSetAsync(cancellationToken);
        return accounts
            .Where(a => a.PrimaryId is null || !excludedIds.Contains(a.PrimaryId.Value))
            .ToDictionary(a => a.Id, a => a.PrimaryId is { } id ? (true, id) : (false, a.Id));
    }

    /// <summary>
    /// Finds when the work on the issue of a pull request started. Only the first pull request of an issue counts, in
    /// any repository: for later ones, the time would include the work on those before it. Returns null without a
    /// connection to Jira.
    /// </summary>
    private static async Task<Dictionary<long, DateTime>?> LoadWorkStartsAsync(
        BaliseDbContext context, CancellationToken cancellationToken)
    {
        var connection = await context.JiraConnections.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        if (connection is null)
        {
            return null;
        }

        // Compared in memory, because databases differ in whether they ignore case.
        var names = connection.StartStatuses.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var statuses = (await context.IssueStatusChanges.Select(c => c.ToStatus).Distinct().ToListAsync(cancellationToken))
            .Where(names.Contains)
            .ToList();
        var issues = await context.Issues
            .Select(i => new
            {
                i.Key,
                i.InitialStatus,
                i.CreatedAt,
                StartedAt = i.StatusChanges.Where(c => statuses.Contains(c.ToStatus)).Min(c => (DateTime?)c.ChangedAt),
            })
            .ToListAsync(cancellationToken);
        var startByKey = issues
            .Select(i => (i.Key, StartedAt: names.Contains(i.InitialStatus) ? i.CreatedAt : i.StartedAt))
            .Where(i => i.StartedAt is not null)
            .ToDictionary(i => i.Key, i => i.StartedAt!.Value);

        var pullRequests = await context.PullRequests
            .Where(p => p.State != PullRequestState.Declined)
            .Select(p => new { p.Id, p.Title, p.CreatedAt })
            .ToListAsync(cancellationToken);
        return pullRequests
            .SelectMany(p => IssueKey.Find(p.Title), (p, key) => (p.Id, p.CreatedAt, Key: key))
            .Where(p => startByKey.ContainsKey(p.Key))
            .GroupBy(p => p.Key)
            .Select(g => (g.OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).First().Id, StartedAt: startByKey[g.Key]))
            .GroupBy(p => p.Id)
            .ToDictionary(g => g.Key, g => g.Min(p => p.StartedAt));
    }

    private static MergedPullRequest Describe(
        PullRequest pullRequest,
        Dictionary<int, (bool IsContributor, int Id)> people,
        Dictionary<long, DateTime>? workStarts)
    {
        (bool, int)? author = pullRequest.AuthorId is { } authorId ? people[authorId] : null;
        var mergedAt = pullRequest.MergedAt!.Value;
        var reviews = pullRequest.Reviews
            .Where(r => r.SubmittedAt <= mergedAt
                && people.TryGetValue(r.ReviewerId, out var reviewer)
                && reviewer != author)
            .ToList();
        var timeline = new PullRequestTimeline(
            pullRequest.FirstCommitAt,
            pullRequest.CreatedAt,
            pullRequest.ReadyAt,
            mergedAt,
            reviews.Select(r => r.SubmittedAt).ToList(),
            reviews.Where(r => r.Kind == ReviewKind.Approval).Select(r => r.SubmittedAt).ToList(),
            workStarts is not null && workStarts.TryGetValue(pullRequest.Id, out var startedAt) ? startedAt : null);
        return new MergedPullRequest(
            pullRequest.Id,
            pullRequest.Number,
            pullRequest.Title,
            pullRequest.Url,
            pullRequest.RepositoryId,
            pullRequest.Repository!.Name,
            mergedAt,
            reviews.Count > 0,
            CycleTime.From(timeline));
    }

    private static DateOnly GetDate(MergedPullRequest pullRequest) => DateOnly.FromDateTime(pullRequest.MergedAt);

    private static DateTime StartOf(DateOnly date) => date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
}
