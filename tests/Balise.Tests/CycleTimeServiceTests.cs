using Balise.Core.Entities;
using Balise.Core.Metrics;
using Balise.Data.Contributors;
using Balise.Data.Metrics;
using Balise.Data.Projects;
using Balise.Data.PullRequests;
using Balise.Tests.Support;

namespace Balise.Tests;

public sealed class CycleTimeServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 6, 30);

    private readonly TemporaryDirectory _directory = new();
    private readonly TestDatabase _database;
    private readonly CycleTimeService _service;
    private readonly TrackedRepository _web = new() { Name = "web", Url = "https://example.com/web" };
    private readonly TrackedRepository _api = new() { Name = "api", Url = "https://example.com/api" };
    private readonly Contributor _adaContributor = new() { Name = "Ada", Email = "ada@example.com" };
    private readonly Contributor _bobContributor = new() { Name = "Bob", Email = "bob@example.com" };
    private readonly ProviderAccount _ada;
    private readonly ProviderAccount _bob;
    private readonly ProviderAccount _cleo = new() { ExternalId = "cleo", Name = "Cleo" };
    private int _number;

    public CycleTimeServiceTests()
    {
        _database = new TestDatabase(_directory);
        _service = new CycleTimeService(_database);
        _ada = new() { ExternalId = "ada", Name = "Ada", Contributor = _adaContributor };
        _bob = new() { ExternalId = "bob", Name = "Bob", Contributor = _bobContributor };
        using var context = _database.CreateDbContext();
        context.AddRange(_web, _api, _ada, _bob, _cleo);
        context.SaveChanges();
    }

    [Fact]
    public async Task Reports_pull_requests_merged_in_the_period()
    {
        Add(_web, _ada, Today.AddDays(-29), hours: 10);
        Add(_web, _ada, Today.AddDays(-30), hours: 500);
        Add(_api, _ada, Today, hours: 20, reviews: (_cleo, ReviewKind.Approval, 5));
        Add(_api, _ada, Today.AddDays(1), hours: 500);
        Add(_api, _ada, Today, hours: 500, state: PullRequestState.Open);

        var report = await GetAsync();

        Assert.Equal((2, 1), (report.Merged, report.MergedWithoutReview));
        Assert.Equal(new DurationSummary(2, Hours(15), Hours(17.5)), report.Total);
        Assert.Equal(new DurationSummary(1, Hours(5), Hours(5)), report.ToFirstResponse);
        Assert.Equal(["api", "web"], report.PullRequests.Select(p => p.RepositoryName));
        Assert.Equal(30, report.Trend.Count);
        Assert.Equal(new CycleTimeBucket(Today.AddDays(-29), 1, Hours(10)), report.Trend[0]);
        Assert.Equal(new CycleTimeBucket(Today.AddDays(-28), 0, null), report.Trend[1]);
    }

    [Fact]
    public async Task Leaves_out_pull_requests_merged_before_the_import_period_of_their_repository()
    {
        await using (var context = _database.CreateDbContext())
        {
            context.Attach(_web).Entity.PullRequestsSyncedFrom =
                Today.AddDays(-10).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            await context.SaveChangesAsync();
        }

        Add(_web, _ada, Today.AddDays(-11), hours: 500);
        Add(_web, _ada, Today.AddDays(-10), hours: 1);
        Add(_api, _ada, Today.AddDays(-12), hours: 2);

        var report = await _service.GetReportAsync(null, Today);

        Assert.Equal(["api", "web"], Names(report));
        Assert.Equal(Today.AddDays(-12), report.Trend[0].Start);
    }

    [Fact]
    public async Task Filters_by_repository_and_project()
    {
        Add(_web, _ada, Today, hours: 1);
        Add(_api, _ada, Today, hours: 2);
        var projectId = await new ProjectService(_database, _database.Writer).AddAsync("Web", [_web.Id]);

        Assert.Equal(["api"], Names(await _service.GetReportAsync(null, Today, repositoryId: _api.Id)));
        Assert.Equal(["web"], Names(await _service.GetReportAsync(null, Today, projectId: projectId)));
    }

    [Fact]
    public async Task Bots_do_not_count_as_author_or_reviewer()
    {
        Add(_web, _ada, Today, hours: 10,
            reviews: [(_cleo, ReviewKind.Approval, 1), (_bob, ReviewKind.Approval, 4)]);
        Add(_web, _cleo, Today, hours: 1);
        var accounts = new ProviderAccountService(_database, _database.Writer);

        await accounts.SetBotAsync(_cleo.Id, true);

        var report = await GetAsync();
        Assert.Equal(1, report.Merged);
        Assert.Equal(Hours(4), report.ToFirstResponse!.Median);
    }

    [Fact]
    public async Task Excluded_contributors_and_the_identities_linked_to_them_do_not_count()
    {
        Add(_web, _ada, Today, hours: 10);
        Add(_web, _cleo, Today, hours: 5, reviews: (_bob, ReviewKind.Approval, 1));
        var contributors = new ContributorService(_database, _database.Writer);
        await contributors.LinkAsync(_adaContributor.Id, _bobContributor.Id);

        await contributors.SetExcludedAsync(_bobContributor.Id, true);

        var report = await GetAsync();
        Assert.Equal((1, 1), (report.Merged, report.MergedWithoutReview));
        Assert.Equal(Hours(5), report.Total!.Median);
    }

    [Fact]
    public async Task Own_reviews_do_not_count_even_from_another_account()
    {
        Add(_web, _ada, Today, hours: 10,
            reviews: [(_ada, ReviewKind.Comment, 1), (_bob, ReviewKind.Approval, 2)]);
        Assert.Equal(Hours(2), (await GetAsync()).ToFirstResponse!.Median);

        await new ContributorService(_database, _database.Writer).LinkAsync(_bobContributor.Id, _adaContributor.Id);

        Assert.Equal(1, (await GetAsync()).MergedWithoutReview);
    }

    [Fact]
    public async Task Without_jira_the_start_of_the_work_is_not_reported()
    {
        Add(_web, _ada, Today, hours: 1, title: "WEB-1 Search");

        var report = await GetAsync();

        Assert.False(report.IsJiraConnected);
        Assert.Null(report.FromWorkStart);
    }

    [Fact]
    public async Task Work_starts_when_the_issue_first_gets_a_chosen_status()
    {
        ConnectJira("in progress");
        AddIssue("WEB-1", "Backlog", ("In Progress", 30), ("Backlog", 25), ("In Progress", 10));
        AddIssue("WEB-2", "Backlog", ("Done", 30));
        AddIssue("WEB-3", "In Progress", ("Done", 1));
        Add(_web, _ada, Today, hours: 5, title: "bugfix/web-1_search");
        Add(_web, _ada, Today, hours: 4, title: "WEB-2 Never started");
        Add(_web, _ada, Today, hours: 3, title: "WEB-3 Created in progress");
        Add(_web, _ada, Today, hours: 2, title: "WEB-4 Not imported");

        var report = await GetAsync();

        Assert.True(report.IsJiraConnected);
        Assert.Equal([Hours(25), null, Hours(97), null], report.PullRequests.Select(p => p.Time.FromWorkStart));
        Assert.Equal(2, report.FromWorkStart!.Count);
    }

    [Fact]
    public async Task Work_only_counts_for_the_first_pull_request_of_an_issue_in_any_repository()
    {
        ConnectJira("In Progress");
        AddIssue("WEB-1", "Backlog", ("In Progress", 60));
        AddIssue("WEB-2", "Backlog", ("In Progress", 80));
        Add(_web, _ada, Today, hours: 50, state: PullRequestState.Declined, title: "WEB-1 Rejected attempt");
        Add(_api, _ada, Today, hours: 40, title: "WEB-1 Back end");
        Add(_web, _ada, Today, hours: 30, title: "WEB-1 Front end");
        Add(_web, _ada, Today, hours: 20, title: "WEB-1 and WEB-2");

        Assert.Equal([Hours(20), null, Hours(60)], (await GetAsync()).PullRequests.Select(p => p.Time.FromWorkStart));

        // Another filter does not turn a later pull request into the first.
        var filtered = await _service.GetReportAsync(null, Today, repositoryId: _web.Id);
        Assert.Equal([null, Hours(60)], filtered.PullRequests.Select(p => p.Time.FromWorkStart));
    }

    [Fact]
    public async Task Without_pull_requests_there_are_no_summaries()
    {
        var report = await _service.GetReportAsync(null, Today);

        Assert.Equal(0, report.Merged);
        Assert.Null(report.Total);
        Assert.Single(report.Trend);
    }

    public void Dispose() => _directory.Dispose();

    private static TimeSpan Hours(double hours) => TimeSpan.FromHours(hours);

    private static IEnumerable<string> Names(CycleTimeReport report) => report.PullRequests.Select(p => p.RepositoryName);

    private Task<CycleTimeReport> GetAsync() => _service.GetReportAsync(Today.AddDays(-29), Today);

    private void ConnectJira(params string[] startStatuses)
    {
        using var context = _database.CreateDbContext();
        context.JiraConnections.Add(new JiraConnection
        {
            Url = "https://example.atlassian.net", CloudId = "id", Email = "ada@example.com", ProtectedToken = "x",
            StartStatuses = [.. startStatuses],
        });
        context.SaveChanges();
    }

    /// <summary>Adds an issue that was created 100 hours before the time that pull requests are merged today.</summary>
    private void AddIssue(string key, string initialStatus, params (string Status, int HoursBefore)[] changes)
    {
        var mergeTime = Today.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
        using var context = _database.CreateDbContext();
        context.Issues.Add(new Issue
        {
            ExternalId = key, Key = key, Type = "Story", Status = "Done", InitialStatus = initialStatus,
            CreatedAt = mergeTime.AddHours(-100), UpdatedAt = mergeTime,
            StatusChanges = changes.Select(c => new IssueStatusChange
            {
                FromStatus = "", ToStatus = c.Status, ChangedAt = mergeTime.AddHours(-c.HoursBefore),
            }).ToList(),
        });
        context.SaveChanges();
    }

    private void Add(
        TrackedRepository repository, ProviderAccount author, DateOnly mergedOn, int hours,
        PullRequestState state = PullRequestState.Merged, string title = "Change",
        params (ProviderAccount Reviewer, ReviewKind Kind, int AfterHours)[] reviews)
    {
        var mergedAt = mergedOn.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
        var createdAt = mergedAt.AddHours(-hours);
        using var context = _database.CreateDbContext();
        context.PullRequests.Add(new PullRequest
        {
            RepositoryId = repository.Id,
            Number = ++_number,
            Title = title,
            Url = "https://example.com",
            State = state,
            AuthorId = author.Id,
            CreatedAt = createdAt,
            MergedAt = state == PullRequestState.Merged ? mergedAt : null,
            UpdatedAt = mergedAt,
            Reviews = reviews.Select(r => new PullRequestReview
            {
                ReviewerId = r.Reviewer.Id, Kind = r.Kind, SubmittedAt = createdAt.AddHours(r.AfterHours),
            }).ToList(),
        });
        context.SaveChanges();
    }
}
