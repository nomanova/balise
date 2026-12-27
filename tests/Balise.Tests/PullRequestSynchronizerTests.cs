using Balise.Core.Entities;
using Balise.Core.Git;
using Balise.Core.Providers;
using Balise.Data.PullRequests;
using Balise.Data.Sync;
using Balise.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Balise.Tests;

public sealed class PullRequestSynchronizerTests : IDisposable
{
    private static readonly ProviderUser Ada = new("{ada}", "Ada", false);
    private static readonly ProviderUser Bob = new("{bob}", "Bob", false);
    private static readonly ProviderUser App = new("{app}", "App", true);

    // Whole seconds, within the default history.
    private static readonly DateTime Start = DateTime.UtcNow.Date.AddDays(-20);

    private readonly TemporaryDirectory _directory = new();
    private readonly FakePullRequestProvider _provider = new();
    private readonly TestDatabase _database;
    private readonly PullRequestSynchronizer _synchronizer;

    public PullRequestSynchronizerTests()
    {
        _database = new TestDatabase(_directory);
        _synchronizer = new PullRequestSynchronizer(
            _database, _database.Writer, [_provider], _database.TokenProtector, Options.Create(_database.BaliseOptions));
    }

    [Fact]
    public async Task Imports_only_what_changed()
    {
        var id = await AddRepositoryAsync();
        for (var number = 1; number <= 5; number++)
        {
            _provider.PullRequests.Add(Create(number, PullRequestState.Merged, updatedDay: number));
        }

        await SyncAsync(id);
        Assert.Equal([1, 2, 3, 4, 5], (await GetAsync(id)).Select(p => p.Number));

        _provider.Requests.Clear();
        await SyncAsync(id);
        Assert.Empty(_provider.Requests);

        _provider.PullRequests[1] = Create(2, PullRequestState.Merged, updatedDay: 9) with { Title = "Changed" };
        await SyncAsync(id);
        Assert.Equal(["activity 2", "commits 2"], _provider.Requests.Order());
        Assert.Equal("Changed", (await GetAsync(id))[1].Title);
    }

    [Fact]
    public async Task Continues_where_an_interrupted_import_stopped()
    {
        var id = await AddRepositoryAsync();
        for (var number = 1; number <= 5; number++)
        {
            _provider.PullRequests.Add(Create(number, PullRequestState.Merged, updatedDay: number));
        }

        _provider.OnDetails = number =>
        {
            if (number == 4)
            {
                throw new ProviderException("Limit reached.");
            }
        };
        await Assert.ThrowsAsync<ProviderException>(() => SyncAsync(id));
        Assert.Equal([1, 2, 3], (await GetAsync(id)).Select(p => p.Number));

        _provider.OnDetails = _ => { };
        _provider.Requests.Clear();
        await SyncAsync(id);
        Assert.Equal([1, 2, 3, 4, 5], (await GetAsync(id)).Select(p => p.Number));
        Assert.Equal(["commits 4", "commits 5"], _provider.Requests.Where(r => r.StartsWith("commits")).Order());
    }

    [Fact]
    public async Task Update_during_the_import_does_not_skip_others()
    {
        var id = await AddRepositoryAsync();
        for (var number = 1; number <= 5; number++)
        {
            _provider.PullRequests.Add(Create(number, PullRequestState.Declined, updatedDay: number));
        }

        var pages = 0;
        _provider.OnList = () =>
        {
            if (++pages == 2)
            {
                _provider.PullRequests[0] = Create(1, PullRequestState.Declined, updatedDay: 10);
            }
        };
        await SyncAsync(id);

        Assert.Equal([1, 2, 3, 4, 5], (await GetAsync(id)).Select(p => p.Number));
    }

    [Fact]
    public async Task Pull_requests_with_the_same_update_time_do_not_stall_the_import()
    {
        var id = await AddRepositoryAsync();
        _provider.PullRequests.AddRange(
        [
            Create(1, PullRequestState.Declined, updatedDay: 1),
            Create(2, PullRequestState.Declined, updatedDay: 1),
            Create(3, PullRequestState.Declined, updatedDay: 2),
        ]);

        await SyncAsync(id).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal([1, 2, 3], (await GetAsync(id)).Select(p => p.Number));
    }

    [Fact]
    public async Task Remembers_the_first_commit_of_an_open_pull_request_that_is_squashed_later()
    {
        var id = await AddRepositoryAsync();
        _provider.PullRequests.Add(Create(1, PullRequestState.Open, updatedDay: 2));
        _provider.Commits[1] = [new("b", Start.AddDays(2), null, Ada), new("a", Start.AddDays(1), null, Ada)];
        await SyncAsync(id);
        Assert.Equal(["commits 1"], _provider.Requests);

        _provider.PullRequests[0] = Create(1, PullRequestState.Merged, updatedDay: 5);
        _provider.Commits[1] = [new("squashed", Start.AddDays(5), null, Ada)];
        _provider.Activities[1] = new(Start.AddDays(3), Start.AddDays(4), [new(Bob, ReviewKind.Approval, Start.AddDays(3))]);
        await SyncAsync(id);

        var pullRequest = Assert.Single(await GetAsync(id));
        Assert.Equal(Start.AddDays(1), pullRequest.FirstCommitAt);
        Assert.Equal(Start.AddDays(3), pullRequest.ReadyAt);
        Assert.Equal(Start.AddDays(4), pullRequest.MergedAt);
        Assert.Equal("Bob", Assert.Single(pullRequest.Reviews).Reviewer!.Name);
    }

    [Fact]
    public async Task Uses_the_author_date_of_a_commit_that_was_rebased()
    {
        var id = await AddRepositoryAsync();
        await AddCommitAsync(id, "a", "ada@example.com", Start.AddDays(-3));
        _provider.PullRequests.Add(Create(1, PullRequestState.Merged, updatedDay: 5));
        _provider.Commits[1] = [new("a", Start.AddDays(1), "ada@example.com", Ada)];

        await SyncAsync(id);

        Assert.Equal(Start.AddDays(-3), Assert.Single(await GetAsync(id)).FirstCommitAt);
    }

    [Fact]
    public async Task Matches_accounts_to_contributors_and_recognises_apps()
    {
        var id = await AddRepositoryAsync();
        // The mailmap changed the address of this commit, which only the stored commit knows.
        var adaId = await AddCommitAsync(id, "a", "ada@example.com", Start);
        var bobId = await AddCommitAsync(id, "x", "bob@example.com", Start);
        _provider.PullRequests.Add(Create(1, PullRequestState.Merged, updatedDay: 5));
        _provider.Commits[1] =
            [new("a", Start, "old@example.com", Ada), new("squashed", Start, "bob@example.com", Bob)];
        _provider.Activities[1] = new(null, null,
            [new(Bob, ReviewKind.Comment, Start.AddDays(2)), new(App, ReviewKind.Approval, Start.AddDays(2))]);

        await SyncAsync(id);

        var accounts = await new ProviderAccountService(_database, _database.Writer).ListAsync();
        Assert.Equal(
            [("App", true, null), ("Ada", false, adaId), ("Bob", false, (int?)bobId)],
            accounts.Select(a => (a.Name, a.IsBot, a.ContributorId)));
    }

    [Fact]
    public async Task Matches_accounts_by_email_address_when_the_provider_reveals_it()
    {
        var id = await AddRepositoryAsync();
        var adaId = await AddCommitAsync(id, "a", "ada@example.com", Start);
        _provider.PullRequests.Add(
            Create(1, PullRequestState.Merged, updatedDay: 5) with { Author = Ada with { Email = "ada@example.com" } });
        _provider.Commits[1] = [new("b", Start, "ada@example.com", null)];
        _provider.Activities[1] = new(null, null,
            [new(Bob with { Email = "bob@example.com" }, ReviewKind.Approval, Start.AddDays(2))]);

        await SyncAsync(id);

        var accounts = await new ProviderAccountService(_database, _database.Writer).ListAsync();
        Assert.Equal([("Ada", adaId), ("Bob", (int?)null)], accounts.Select(a => (a.Name, a.ContributorId)));
    }

    [Fact]
    public async Task Keeps_the_choice_whether_an_account_is_a_bot()
    {
        var id = await AddRepositoryAsync();
        _provider.PullRequests.Add(Create(1, PullRequestState.Declined, updatedDay: 1) with { Author = App });
        await SyncAsync(id);
        var service = new ProviderAccountService(_database, _database.Writer);
        await service.SetBotAsync((await service.ListAsync()).Single().Id, false);

        _provider.PullRequests[0] = Create(1, PullRequestState.Declined, updatedDay: 2) with { Author = App };
        await SyncAsync(id);

        Assert.False((await service.ListAsync()).Single().IsBot);
    }

    [Fact]
    public async Task Longer_history_imports_older_pull_requests()
    {
        var id = await AddRepositoryAsync();
        _database.BaliseOptions.PullRequestHistory = TimeSpan.FromDays(10);
        _provider.PullRequests.Add(Create(1, PullRequestState.Declined, updatedDay: 1));
        _provider.PullRequests.Add(Create(2, PullRequestState.Declined, updatedDay: 15));
        await SyncAsync(id);
        Assert.Equal([2], (await GetAsync(id)).Select(p => p.Number));

        _database.BaliseOptions.PullRequestHistory = TimeSpan.MaxValue;
        await SyncAsync(id);
        Assert.Equal([1, 2], (await GetAsync(id)).Select(p => p.Number));
    }

    [Fact]
    public async Task Ignores_repositories_without_a_provider()
    {
        var id = await _database.AddRepositoryAsync("https://example.com/web.git");
        _provider.OnList = () => Assert.Fail("Should not be called.");

        await SyncAsync(id);

        Assert.Null((await _database.GetRepositoryAsync(id)).PullRequestsSyncedUntil);
    }

    [Fact]
    public async Task Removing_the_repository_removes_everything_but_known_bots()
    {
        var id = await AddRepositoryAsync();
        await AddCommitAsync(id, "a", "ada@example.com", Start);
        _provider.PullRequests.Add(Create(1, PullRequestState.Merged, updatedDay: 5));
        _provider.Commits[1] = [new("a", Start, "ada@example.com", Ada)];
        _provider.Activities[1] = new(null, null, [new(App, ReviewKind.Approval, Start), new(Bob, ReviewKind.Comment, Start)]);
        await SyncAsync(id);

        await new RepositorySynchronizer(
            _database, _database.Writer, new FakeGitClient(), _database.TokenProtector,
            Options.Create(_database.BaliseOptions)).DeleteAsync(id, default);

        await using var context = _database.CreateDbContext();
        Assert.False(await context.PullRequests.AnyAsync());
        Assert.False(await context.PullRequestReviews.AnyAsync());
        Assert.False(await context.Contributors.AnyAsync());
        Assert.Equal(["App"], await context.ProviderAccounts.Select(a => a.Name).ToListAsync());
    }

    public void Dispose() => _directory.Dispose();

    private static ProviderPullRequest Create(int number, PullRequestState state, int updatedDay) => new(
        number, $"Change {number}", $"https://bitbucket.org/team/web/pull-requests/{number}", state, Ada,
        Start, Start.AddDays(updatedDay), null);

    private Task<int> AddRepositoryAsync() => _database.AddRepositoryAsync(FakePullRequestProvider.RepositoryUrl);

    private Task SyncAsync(int id) => _synchronizer.SyncAsync(id, null, default);

    private async Task<int> AddCommitAsync(int repositoryId, string sha, string email, DateTime authoredAt)
    {
        await using var context = _database.CreateDbContext();
        var commit = new Commit
        {
            RepositoryId = repositoryId,
            Contributor = new Contributor { Name = email, Email = email },
            Sha = sha,
            AuthoredAt = authoredAt,
            AuthorDate = DateOnly.FromDateTime(authoredAt),
        };
        context.Commits.Add(commit);
        await context.SaveChangesAsync();
        return commit.ContributorId;
    }

    private async Task<List<PullRequest>> GetAsync(int repositoryId)
    {
        await using var context = _database.CreateDbContext();
        return await context.PullRequests.AsNoTracking()
            .Include(p => p.Reviews).ThenInclude(r => r.Reviewer)
            .Where(p => p.RepositoryId == repositoryId)
            .OrderBy(p => p.Number)
            .ToListAsync();
    }
}
