namespace Balise.Core.Metrics;

/// <summary>The moments in the life of a merged pull request. Reviews are only those that count.</summary>
/// <param name="WorkStartedAt">When work on its issue started, or null when not known.</param>
public sealed record PullRequestTimeline(
    DateTime? FirstCommitAt,
    DateTime CreatedAt,
    DateTime? ReadyAt,
    DateTime MergedAt,
    IReadOnlyList<DateTime> Reviews,
    IReadOnlyList<DateTime> Approvals,
    DateTime? WorkStartedAt = null);

/// <summary>How long a merged pull request took. A phase is null when it cannot be determined.</summary>
/// <param name="Total">From the first commit to the merge, or from its creation when the first commit is not known.</param>
/// <param name="ToPullRequest">
/// From the first commit until the pull request was ready for review. When the first commit is not known, this is the
/// time it was a draft, which is a minimum. Work before the first commit is not included, so this is not coding time.
/// </param>
/// <param name="ToFirstResponse">From then until the first review. Includes the time spent on reviewing.</param>
/// <param name="ToLastApproval">From the first review until the last approval. Zero when they are the same.</param>
/// <param name="ToMerge">From the last approval until the merge.</param>
/// <param name="FromWorkStart">
/// From the start of the work on the issue until the pull request was ready for review. This overlaps with
/// <paramref name="ToPullRequest"/> and is not part of the total. Null when the issue was only updated afterwards.
/// </param>
public sealed record CycleTime(
    TimeSpan Total,
    TimeSpan? ToPullRequest,
    TimeSpan? ToFirstResponse,
    TimeSpan? ToLastApproval,
    TimeSpan? ToMerge,
    TimeSpan? FromWorkStart = null)
{
    public static CycleTime From(PullRequestTimeline timeline)
    {
        // A first commit after the creation means that the merge or a rebase replaced the original commits.
        var firstCommit = timeline.FirstCommitAt <= timeline.CreatedAt ? timeline.FirstCommitAt : null;
        var ready = timeline.ReadyAt is { } readyAt && readyAt > timeline.CreatedAt && readyAt <= timeline.MergedAt
            ? readyAt
            : timeline.CreatedAt;

        // Without the first commit, only the time as a draft is known.
        var start = firstCommit ?? (ready > timeline.CreatedAt ? timeline.CreatedAt : null);

        var firstReview = FindFirst(timeline.Reviews.Concat(timeline.Approvals), timeline.MergedAt);
        var lastApproval = FindLast(timeline.Approvals, timeline.MergedAt);

        // A draft can already be reviewed, which means that nobody had to wait.
        firstReview = Latest(firstReview, ready);
        lastApproval = Latest(lastApproval, ready);
        return new CycleTime(
            timeline.MergedAt - (firstCommit ?? timeline.CreatedAt),
            ready - start,
            firstReview - ready,
            lastApproval - firstReview,
            timeline.MergedAt - lastApproval,
            timeline.WorkStartedAt <= ready ? ready - timeline.WorkStartedAt : null);
    }

    private static DateTime? FindFirst(IEnumerable<DateTime> times, DateTime until) =>
        times.Where(t => t <= until).Select(t => (DateTime?)t).Min();

    private static DateTime? FindLast(IEnumerable<DateTime> times, DateTime until) =>
        times.Where(t => t <= until).Select(t => (DateTime?)t).Max();

    private static DateTime? Latest(DateTime? time, DateTime minimum) => time < minimum ? minimum : time;
}

/// <summary>The middle and the slower end of a set of durations.</summary>
/// <param name="Count">The number of pull requests for which the duration is known.</param>
public sealed record DurationSummary(int Count, TimeSpan Median, TimeSpan Percentile75)
{
    /// <summary>Summarises the known durations, or returns null when there are none.</summary>
    public static DurationSummary? From(IEnumerable<TimeSpan?> durations)
    {
        var sorted = durations.OfType<TimeSpan>().Order().ToList();
        return sorted.Count == 0
            ? null
            : new DurationSummary(sorted.Count, GetPercentile(sorted, 0.5), GetPercentile(sorted, 0.75));
    }

    /// <summary>Interpolates between the two nearest values, as spreadsheets do.</summary>
    private static TimeSpan GetPercentile(List<TimeSpan> sorted, double fraction)
    {
        var position = (sorted.Count - 1) * fraction;
        var lower = (int)position;
        var upper = Math.Min(lower + 1, sorted.Count - 1);
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower));
    }
}
