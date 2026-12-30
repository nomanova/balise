namespace Balise.Core.Metrics;

/// <param name="Median">The median cycle time, or null when nothing was merged.</param>
public sealed record CycleTimeBucket(DateOnly Start, int Merged, TimeSpan? Median);

public sealed record MergedPullRequest(
    long Id,
    int Number,
    string Title,
    string Url,
    int RepositoryId,
    string RepositoryName,
    DateTime MergedAt,
    bool IsReviewed,
    CycleTime Time);

/// <summary>Cycle time figures for the pull requests merged in one period. Summaries are null without any data.</summary>
/// <param name="IsJiraConnected">Whether the start of the work can be known at all.</param>
/// <param name="PullRequests">All merged pull requests, slowest first.</param>
public sealed record CycleTimeReport(
    int Merged,
    int MergedWithoutReview,
    DurationSummary? Total,
    DurationSummary? ToPullRequest,
    DurationSummary? ToFirstResponse,
    DurationSummary? ToLastApproval,
    DurationSummary? ToMerge,
    DurationSummary? FromWorkStart,
    bool IsJiraConnected,
    BucketSize BucketSize,
    IReadOnlyList<CycleTimeBucket> Trend,
    IReadOnlyList<MergedPullRequest> PullRequests);
