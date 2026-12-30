using Balise.Core.Entities;
using Balise.Core.Git;
using Balise.Core.Providers;
using Balise.Data.Issues;
using Balise.Data.PullRequests;
using Balise.Data.Sync;
using Balise.Tests.Support;
using Balise.Web.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Balise.Tests;

public sealed class SyncServiceTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly TemporaryDirectory _directory = new();
    private readonly FakeGitClient _git = new();
    private readonly FakePullRequestProvider _provider = new();
    private readonly FakeJiraClient _jira = new();
    private readonly TestDatabase _database;
    private readonly SyncService _service;

    public SyncServiceTests()
    {
        _database = new TestDatabase(_directory);
        _service = CreateService();
    }

    [Fact]
    public async Task Requests_during_a_sync_lead_to_one_follow_up_run()
    {
        var release = new TaskCompletionSource();
        var running = 0;
        var overlapped = false;
        _git.OnFetch = async (_, _) =>
        {
            overlapped |= Interlocked.Increment(ref running) > 1;
            await release.Task;
            Interlocked.Decrement(ref running);
        };
        var id = await _database.AddRepositoryAsync("https://example.com/a");
        await _service.StartAsync(default);

        await _service.RequestAsync(id);
        await WaitUntilAsync(() => _git.Fetches.Count == 1);
        await _service.RequestAsync(id);
        await _service.RequestAsync(id);
        await _service.RequestAsync(id);
        release.SetResult();

        await WaitForStatusAsync(id, SyncStatus.Succeeded);
        Assert.Equal(2, _git.Fetches.Count);
        Assert.False(overlapped);
    }

    [Fact]
    public async Task Failure_is_recorded_without_affecting_other_repositories()
    {
        _git.OnFetch = (remote, _) => remote.Url.EndsWith("bad", StringComparison.Ordinal)
            ? throw new GitException("Access was denied.")
            : Task.CompletedTask;
        var bad = await _database.AddRepositoryAsync("https://example.com/bad");
        var good = await _database.AddRepositoryAsync("https://example.com/good");
        await _service.StartAsync(default);

        await _service.RequestAsync(bad);
        await _service.RequestAsync(good);

        await WaitForStatusAsync(good, SyncStatus.Succeeded);
        await WaitForStatusAsync(bad, SyncStatus.Failed);
        Assert.Equal("Access was denied.", (await _database.GetRepositoryAsync(bad)).LastError);

        _git.OnFetch = (_, _) => Task.CompletedTask;
        await _service.RequestAsync(bad);
        await WaitForStatusAsync(bad, SyncStatus.Succeeded);
        Assert.Null((await _database.GetRepositoryAsync(bad)).LastError);
    }

    [Fact]
    public async Task Runs_no_more_syncs_than_allowed_and_starts_waiting_ones_later()
    {
        _database.BaliseOptions.MaxConcurrentSyncs = 2;
        var release = new TaskCompletionSource();
        _git.OnFetch = (_, _) => release.Task;
        var ids = new List<int>();
        for (var i = 0; i < 3; i++)
        {
            ids.Add(await _database.AddRepositoryAsync($"https://example.com/{i}", r => r.SyncRequestedAt = DateTime.UtcNow));
        }

        await _service.StartAsync(default);
        await WaitUntilAsync(() => _git.Fetches.Count == 2);
        await _service.RequestAsync(ids[0]);
        await Task.Delay(200);
        Assert.Equal(2, _git.Fetches.Count);

        release.SetResult();
        foreach (var id in ids)
        {
            await WaitForStatusAsync(id, SyncStatus.Succeeded);
        }
    }

    [Fact]
    public async Task Sync_interrupted_by_shutdown_runs_again_after_restart()
    {
        _git.OnFetch = (_, cancellationToken) => Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
        var id = await _database.AddRepositoryAsync("https://example.com/a");
        await _service.StartAsync(default);
        await _service.RequestAsync(id);
        await WaitUntilAsync(() => _git.Fetches.Count == 1);
        await _service.StopAsync(default);
        Assert.Equal(SyncStatus.Running, (await _database.GetRepositoryAsync(id)).Status);

        _git.OnFetch = (_, _) => Task.CompletedTask;
        using var restarted = CreateService();
        await restarted.StartAsync(default);

        await WaitForStatusAsync(id, SyncStatus.Succeeded);
        await restarted.StopAsync(default);
    }

    [Fact]
    public async Task Only_syncs_repositories_that_are_due()
    {
        _database.BaliseOptions.SyncInterval = TimeSpan.FromHours(1);
        var recent = await _database.AddRepositoryAsync(
            "https://example.com/recent", r => r.LastSyncStartedAt = DateTime.UtcNow.AddMinutes(-59));
        var due = await _database.AddRepositoryAsync(
            "https://example.com/due", r => r.LastSyncStartedAt = DateTime.UtcNow.AddMinutes(-61));

        await _service.StartAsync(default);

        await WaitForStatusAsync(due, SyncStatus.Succeeded);
        Assert.Equal(["https://example.com/due"], _git.Fetches);
        Assert.Null((await _database.GetRepositoryAsync(recent)).SyncRequestedAt);
    }

    [Fact]
    public async Task Removing_a_repository_stops_its_sync()
    {
        _git.OnFetch = (_, cancellationToken) => Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
        var id = await _database.AddRepositoryAsync("https://example.com/a");
        await _service.StartAsync(default);
        await _service.RequestAsync(id);
        await WaitUntilAsync(() => _git.Fetches.Count == 1);

        await _service.RemoveRepositoryAsync(id).WaitAsync(Timeout);

        await using var context = _database.CreateDbContext();
        Assert.False(await context.Repositories.AnyAsync());
    }

    [Fact]
    public async Task Failure_to_import_pull_requests_does_not_fail_the_sync()
    {
        _provider.OnList = () => throw new ProviderException("No access.");
        var id = await _database.AddRepositoryAsync(FakePullRequestProvider.RepositoryUrl);
        await _service.StartAsync(default);

        await _service.RequestAsync(id);
        await WaitForStatusAsync(id, SyncStatus.Succeeded);
        var repository = await _database.GetRepositoryAsync(id);
        Assert.Equal("No access.", repository.PullRequestError);
        Assert.Null(repository.LastError);

        _provider.OnList = () => { };
        await _service.RequestAsync(id);
        await WaitForStatusAsync(id, SyncStatus.Succeeded);
        Assert.Null((await _database.GetRepositoryAsync(id)).PullRequestError);
    }

    [Fact]
    public async Task Failure_to_import_issues_does_not_fail_the_sync()
    {
        var jira = new JiraService(_database, _database.Writer, _jira, _database.TokenProtector);
        await jira.SaveAsync("https://example.atlassian.net", "ada@example.com", "secret", ["In Progress"]);
        _provider.PullRequests.Add(new(
            1, "WEB-1", "https://example.com", PullRequestState.Declined, null, DateTime.UtcNow, DateTime.UtcNow, null));
        _jira.OnRead = () => throw new ProviderException("No access.");
        var id = await _database.AddRepositoryAsync(FakePullRequestProvider.RepositoryUrl);
        await _service.StartAsync(default);

        await _service.RequestAllAsync();

        await WaitForStatusAsync(id, SyncStatus.Succeeded);
        Assert.Null((await _database.GetRepositoryAsync(id)).PullRequestError);
        Assert.Equal("No access.", (await jira.FindAsync())!.LastError);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _service.StopAsync(default);
        _service.Dispose();
        _directory.Dispose();
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(Timeout);
        while (!condition())
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    private async Task WaitForStatusAsync(int id, SyncStatus status)
    {
        using var timeout = new CancellationTokenSource(Timeout);
        while (await _database.GetRepositoryAsync(id) is var r && (r.Status != status || r.SyncRequestedAt is not null))
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    private SyncService CreateService()
    {
        var options = Options.Create(_database.BaliseOptions);
        var synchronizer = new RepositorySynchronizer(
            _database, _database.Writer, _git, _database.TokenProtector, options);
        var pullRequestSynchronizer = new PullRequestSynchronizer(
            _database, _database.Writer, [_provider], _database.TokenProtector, options);
        var issueSynchronizer = new IssueSynchronizer(_database, _database.Writer, _jira, _database.TokenProtector);
        return new SyncService(
            _database, synchronizer, pullRequestSynchronizer, issueSynchronizer, options, NullLogger<SyncService>.Instance);
    }
}
