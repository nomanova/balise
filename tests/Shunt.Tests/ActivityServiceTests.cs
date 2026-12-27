using Shunt.Core.Entities;
using Shunt.Data.Metrics;
using Shunt.Tests.Support;

namespace Shunt.Tests;

public sealed class ActivityServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 6, 30);

    private readonly TemporaryDirectory _directory = new();
    private readonly TestDatabase _database;
    private readonly ActivityService _service;

    public ActivityServiceTests()
    {
        _database = new TestDatabase(_directory);
        _service = new ActivityService(_database);
        using var context = _database.CreateDbContext();
        var web = new TrackedRepository { Name = "web", Url = "https://example.com/web" };
        var api = new TrackedRepository { Name = "api", Url = "https://example.com/api" };
        var ada = new Contributor { Name = "Ada", Email = "ada@example.com" };
        var bob = new Contributor { Name = "Bob", Email = "bob@example.com" };
        context.Commits.AddRange(
            Create(web, ada, daysAgo: 0, added: 10, removed: 1),
            Create(web, ada, daysAgo: 0, added: 20, removed: 2),
            Create(api, ada, daysAgo: 1, added: 5, removed: 5),
            Create(web, bob, daysAgo: 0, added: 7, removed: 0),
            Create(web, bob, daysAgo: 29, added: 100, removed: 50),
            Create(web, bob, daysAgo: 30, added: 1000, removed: 0),
            Create(web, bob, daysAgo: 0, added: 0, removed: 0, isMerge: true),
            Create(web, bob, daysAgo: -1, added: 0, removed: 0));
        context.SaveChanges();
        (WebId, ApiId, AdaId) = (web.Id, api.Id, ada.Id);
    }

    private int WebId { get; }

    private int ApiId { get; }

    private int AdaId { get; }

    [Fact]
    public async Task Totals_cover_the_period_without_merges()
    {
        var report = await _service.GetReportAsync(new ActivityFilter(Today.AddDays(-29), Today));

        Assert.Equal(new(5, 142, 58, 2, 3), report.Totals);
        Assert.Equal(30, report.Trend.Count);
        Assert.Equal(report.Totals.Commits, report.Trend.Sum(b => b.Totals.Commits));
        Assert.Equal(1, report.Trend[0].Totals.Commits);
    }

    [Fact]
    public async Task Filters_by_repository_and_contributor()
    {
        var web = await _service.GetReportAsync(new ActivityFilter(Today.AddDays(-29), Today, RepositoryId: WebId));
        Assert.Equal(new(4, 137, 53, 2, 2), web.Totals);

        var ada = await _service.GetReportAsync(new ActivityFilter(Today.AddDays(-29), Today, ContributorId: AdaId));
        Assert.Equal(new(3, 35, 8, 1, 2), ada.Totals);
    }

    [Fact]
    public async Task Breaks_down_by_contributor_and_repository()
    {
        var report = await _service.GetReportAsync(new ActivityFilter(Today.AddDays(-29), Today));

        Assert.Equal([("Ada", 3), ("Bob", 2)], report.Contributors.Select(c => (c.Name, c.Totals.Commits)));
        Assert.Equal([(WebId, 4), (ApiId, 1)], report.Repositories.Select(r => (r.Id, r.Totals.Commits)));
        Assert.Equal(Today.AddDays(-1), report.Repositories[1].LastActive);
    }

    [Fact]
    public async Task All_time_starts_at_the_first_commit()
    {
        var report = await _service.GetReportAsync(new ActivityFilter(null, Today));

        Assert.Equal(6, report.Totals.Commits);
        Assert.Equal(31, report.Trend.Count);
        Assert.Equal(1000, report.Trend[0].Totals.LinesAdded);
    }

    [Fact]
    public async Task No_activity_gives_an_empty_report()
    {
        var report = await _service.GetReportAsync(new ActivityFilter(null, Today, RepositoryId: 999));

        Assert.Equal(new(0, 0, 0, 0, 0), report.Totals);
        Assert.Empty(report.Contributors);
    }

    public void Dispose() => _directory.Dispose();

    private static Commit Create(
        TrackedRepository repository, Contributor contributor, int daysAgo, int added, int removed, bool isMerge = false) =>
        new()
        {
            Repository = repository,
            Contributor = contributor,
            Sha = Guid.NewGuid().ToString("N"),
            AuthorDate = Today.AddDays(-daysAgo),
            LinesAdded = added,
            LinesRemoved = removed,
            IsMerge = isMerge,
        };
}
