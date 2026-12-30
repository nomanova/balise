using Balise.Core.Metrics;

namespace Balise.Tests;

public sealed class CycleTimeTests
{
    private static readonly DateTime Created = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Phases_add_up_to_the_total()
    {
        var time = CycleTime.From(Create(first: -10, merged: 20, reviews: [2, 4], approvals: [5, 8]));

        Assert.Equal(new CycleTime(Hours(30), Hours(10), Hours(2), Hours(6), Hours(12)), time);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(3)]
    public void Without_the_original_commits_the_total_starts_at_the_creation(int? first)
    {
        var time = CycleTime.From(Create(first, merged: 20, reviews: [], approvals: [5]));

        Assert.Equal(new CycleTime(Hours(20), null, Hours(5), Hours(0), Hours(15)), time);
    }

    [Fact]
    public void Without_a_review_only_the_total_and_the_first_phase_are_known()
    {
        var time = CycleTime.From(Create(first: -1, merged: 20, reviews: [], approvals: []));

        Assert.Equal(new CycleTime(Hours(21), Hours(1), null, null, null), time);
    }

    [Fact]
    public void Without_an_approval_the_end_of_the_review_is_unknown()
    {
        var time = CycleTime.From(Create(first: -1, merged: 20, reviews: [4], approvals: []));

        Assert.Equal(new CycleTime(Hours(21), Hours(1), Hours(4), null, null), time);
    }

    [Fact]
    public void Reviews_after_the_merge_do_not_count()
    {
        var time = CycleTime.From(Create(first: -1, merged: 20, reviews: [4, 30], approvals: [6, 25]));

        Assert.Equal(new CycleTime(Hours(21), Hours(1), Hours(4), Hours(2), Hours(14)), time);
    }

    [Fact]
    public void Waiting_starts_when_a_draft_is_ready()
    {
        var time = CycleTime.From(Create(first: -1, merged: 20, reviews: [], approvals: [9], ready: 6));
        Assert.Equal(new CycleTime(Hours(21), Hours(7), Hours(3), Hours(0), Hours(11)), time);

        // Reviewed while it was still a draft.
        time = CycleTime.From(Create(first: -1, merged: 20, reviews: [2], approvals: [9], ready: 6));
        Assert.Equal(new CycleTime(Hours(21), Hours(7), Hours(0), Hours(3), Hours(11)), time);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(19)]
    public void Without_the_original_commits_the_first_phase_is_the_time_as_a_draft(int? first)
    {
        var time = CycleTime.From(Create(first, merged: 20, reviews: [], approvals: [9], ready: 6));

        Assert.Equal(new CycleTime(Hours(20), Hours(6), Hours(3), Hours(0), Hours(11)), time);
    }

    [Theory]
    [InlineData(-5, 11)]
    [InlineData(6, 0)]
    [InlineData(7, null)]
    public void Time_from_the_start_of_the_work_ends_when_the_pull_request_is_ready(int started, int? expected)
    {
        var timeline = Create(first: -1, merged: 20, reviews: [], approvals: [], ready: 6);

        var time = CycleTime.From(timeline with { WorkStartedAt = Created.AddHours(started) });

        Assert.Equal(expected is { } hours ? Hours(hours) : null, time.FromWorkStart);
        Assert.Equal((Hours(21), Hours(7)), (time.Total, time.ToPullRequest));
    }

    [Fact]
    public void Summary_interpolates_and_skips_unknown_durations()
    {
        Assert.Null(DurationSummary.From([null]));
        Assert.Equal(new DurationSummary(1, Hours(3), Hours(3)), DurationSummary.From([Hours(3)]));
        Assert.Equal(
            new DurationSummary(4, Hours(2.5), Hours(3.25)),
            DurationSummary.From([Hours(4), null, Hours(1), Hours(3), Hours(2)]));
    }

    private static TimeSpan Hours(double hours) => TimeSpan.FromHours(hours);

    private static PullRequestTimeline Create(int? first, int merged, int[] reviews, int[] approvals, int? ready = null) =>
        new(
            first is { } f ? Created.AddHours(f) : null,
            Created,
            ready is { } r ? Created.AddHours(r) : null,
            Created.AddHours(merged),
            reviews.Select(h => Created.AddHours(h)).ToList(),
            approvals.Select(h => Created.AddHours(h)).ToList());
}
