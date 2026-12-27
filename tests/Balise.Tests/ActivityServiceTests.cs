using Balise.Core.Entities;
using Balise.Data.Contributors;
using Balise.Data.Metrics;
using Balise.Data.Projects;
using Balise.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace Balise.Tests;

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
        (WebId, ApiId, AdaId, BobId) = (web.Id, api.Id, ada.Id, bob.Id);
    }

    private int WebId { get; }

    private int ApiId { get; }

    private int AdaId { get; }

    private int BobId { get; }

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
    public async Task Filters_by_project()
    {
        var projects = new ProjectService(_database, _database.Writer);
        var apiProject = await projects.AddAsync("API", [ApiId]);
        var allProject = await projects.AddAsync("All", [WebId, ApiId]);
        var emptyProject = await projects.AddAsync("Empty", []);
        var filter = new ActivityFilter(Today.AddDays(-29), Today);

        Assert.Equal(new(1, 5, 5, 1, 1), (await _service.GetReportAsync(filter with { ProjectId = apiProject })).Totals);
        Assert.Equal(new(5, 142, 58, 2, 3), (await _service.GetReportAsync(filter with { ProjectId = allProject })).Totals);
        Assert.Equal(0, (await _service.GetReportAsync(filter with { ProjectId = emptyProject })).Totals.Commits);
    }

    [Fact]
    public async Task Combines_the_project_with_the_other_filters()
    {
        var projects = new ProjectService(_database, _database.Writer);
        var filter = new ActivityFilter(Today.AddDays(-29), Today, ProjectId: await projects.AddAsync("Web", [WebId]));

        Assert.Equal(2, (await _service.GetReportAsync(filter with { ContributorId = AdaId })).Totals.Commits);
        Assert.Equal(4, (await _service.GetReportAsync(filter with { RepositoryId = WebId })).Totals.Commits);
        Assert.Equal(0, (await _service.GetReportAsync(filter with { RepositoryId = ApiId })).Totals.Commits);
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
    public async Task Linked_identities_count_as_their_primary_contributor()
    {
        await using (var context = _database.CreateDbContext())
        {
            (await context.Contributors.SingleAsync(c => c.Id == BobId)).PrimaryContributorId = AdaId;
            await context.SaveChangesAsync();
        }

        var all = await _service.GetReportAsync(new ActivityFilter(Today.AddDays(-29), Today));
        var ada = await _service.GetReportAsync(new ActivityFilter(Today.AddDays(-29), Today, ContributorId: AdaId));

        // Both identities were active today, which counts as one active day and one active contributor.
        Assert.Equal(new(5, 142, 58, 1, 3), all.Totals);
        Assert.Equal(all.Totals, ada.Totals);
        Assert.Equal(1, all.Trend[^1].Totals.ActiveContributors);
        var contributor = Assert.Single(all.Contributors);
        Assert.Equal((AdaId, "Ada", "ada@example.com"), (contributor.Id, contributor.Name, contributor.Detail));
        Assert.Equal(all.Totals, contributor.Totals);
    }

    [Fact]
    public async Task Excluded_contributors_do_not_count_until_included_again()
    {
        var contributors = new ContributorService(_database, _database.Writer);
        var filter = new ActivityFilter(Today.AddDays(-29), Today);

        await contributors.SetExcludedAsync(AdaId, true);

        var report = await _service.GetReportAsync(filter);
        Assert.Equal(new(2, 107, 50, 1, 2), report.Totals);
        Assert.Equal(2, report.Trend.Sum(b => b.Totals.Commits));
        Assert.Equal(["Bob"], report.Contributors.Select(c => c.Name));
        Assert.Equal([WebId], report.Repositories.Select(r => r.Id));

        await contributors.SetExcludedAsync(AdaId, false);

        Assert.Equal(5, (await _service.GetReportAsync(filter)).Totals.Commits);
    }

    [Fact]
    public async Task Excluding_covers_linked_identities_until_they_are_unlinked()
    {
        var contributors = new ContributorService(_database, _database.Writer);
        var filter = new ActivityFilter(Today.AddDays(-29), Today);
        await contributors.SetExcludedAsync(AdaId, true);

        await contributors.LinkAsync(BobId, AdaId);
        Assert.Equal(0, (await _service.GetReportAsync(filter)).Totals.Commits);

        await contributors.UnlinkAsync(BobId);
        Assert.Equal(["Bob"], (await _service.GetReportAsync(filter)).Contributors.Select(c => c.Name));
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
