using Balise.Core.Git;
using Balise.Data.Contributors;
using Balise.Data.Sync;
using Balise.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Balise.Tests;

public sealed class RepositorySynchronizerTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly TestDatabase _database;
    private readonly TestRemote _remote;
    private readonly RepositorySynchronizer _synchronizer;

    public RepositorySynchronizerTests()
    {
        _database = new TestDatabase(_directory);
        _remote = new TestRemote(_directory.Combine("remote"));
        _synchronizer = CreateSynchronizer(new LibGit2GitClient());
    }

    [Fact]
    public async Task Stores_each_commit_once()
    {
        var id = await _database.AddRepositoryAsync(_remote.Path);
        var first = _remote.Commit("a.txt", "1\n");
        await SyncAsync(id);
        var second = _remote.Commit("a.txt", "1\n2\n");
        await SyncAsync(id);
        await SyncAsync(id);

        Assert.Equal(
            new[] { first, second }.Order(), (await _database.GetCommitsAsync(id)).Select(c => c.Sha).Order());
        Assert.Equal("main", (await _database.GetRepositoryAsync(id)).DefaultBranch);
    }

    [Fact]
    public async Task Removes_commits_dropped_by_a_force_push_and_their_contributors()
    {
        var id = await _database.AddRepositoryAsync(_remote.Path);
        var kept = _remote.Commit("a.txt", "1\n");
        _remote.Commit("a.txt", "2\n", "Bob", "bob@example.com");
        await SyncAsync(id);

        _remote.DropCommits(1);
        var replacement = _remote.Commit("a.txt", "3\n");
        await SyncAsync(id);

        Assert.Equal(
            new[] { kept, replacement }.Order(), (await _database.GetCommitsAsync(id)).Select(c => c.Sha).Order());
        Assert.Equal(["ada@example.com"], await GetContributorEmailsAsync());
    }

    [Fact]
    public async Task Uses_the_calendar_date_of_the_author()
    {
        var id = await _database.AddRepositoryAsync(_remote.Path);
        _remote.Commit("a.txt", "1\n", when: new DateTimeOffset(2026, 3, 2, 0, 30, 0, TimeSpan.FromHours(2)));
        await SyncAsync(id);

        var commit = Assert.Single(await _database.GetCommitsAsync(id));
        Assert.Equal(new DateOnly(2026, 3, 2), commit.AuthorDate);
        Assert.Equal(new DateTime(2026, 3, 1, 22, 30, 0, DateTimeKind.Utc), commit.AuthoredAt);
        Assert.Equal(DateTimeKind.Utc, commit.AuthoredAt.Kind);
    }

    [Fact]
    public async Task Contributor_is_matched_by_email_and_has_the_most_recent_name()
    {
        var id = await _database.AddRepositoryAsync(_remote.Path);
        var start = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        _remote.Commit("a.txt", "1\n", "ada", "ADA@example.com", start);
        _remote.Commit("a.txt", "2\n", "Ada Lovelace", "ada@example.com", start.AddDays(1));
        await SyncAsync(id);

        var contributor = (await _database.GetCommitsAsync(id)).Select(c => c.Contributor!.Name).Distinct();
        Assert.Equal(["Ada Lovelace"], contributor);
    }

    [Fact]
    public async Task Changed_mailmap_is_applied_to_commits_already_stored()
    {
        var id = await _database.AddRepositoryAsync(_remote.Path);
        _remote.Commit("a.txt", "1\n", "ada", "old@example.com");
        await SyncAsync(id);

        _remote.Commit(".mailmap", "Ada <ada@example.com> <old@example.com>\n");
        await SyncAsync(id);

        Assert.Equal(2, (await _database.GetCommitsAsync(id)).Count);
        Assert.Equal(["ada@example.com"], await GetContributorEmailsAsync());
    }

    [Fact]
    public async Task Changed_exclusions_are_applied_to_commits_already_stored()
    {
        var id = await _database.AddRepositoryAsync(_remote.Path);
        _remote.Commit("generated.txt", "1\n");
        await SyncAsync(id);
        Assert.Equal(1, Assert.Single(await _database.GetCommitsAsync(id)).LinesAdded);

        _database.BaliseOptions.ExcludedFilePatterns.Add("**/generated.txt");
        await SyncAsync(id);

        Assert.Equal(0, Assert.Single(await _database.GetCommitsAsync(id)).LinesAdded);
    }

    [Fact]
    public async Task Parallel_syncs_share_contributors()
    {
        using var otherRemote = new TestRemote(_directory.Combine("other"));
        for (var i = 0; i < 20; i++)
        {
            _remote.Commit("a.txt", $"{i}\n", $"Person {i}", $"{i}@example.com");
            otherRemote.Commit("b.txt", $"{i}\n", $"Person {i}", $"{i}@example.com");
        }

        var first = await _database.AddRepositoryAsync(_remote.Path);
        var second = await _database.AddRepositoryAsync(otherRemote.Path);
        await Task.WhenAll(SyncAsync(first), SyncAsync(second));

        Assert.Equal(20, (await GetContributorEmailsAsync()).Count);
        Assert.Equal(20, (await _database.GetCommitsAsync(second)).Count);
    }

    [Fact]
    public async Task Deleting_a_repository_keeps_the_others_intact()
    {
        using var otherRemote = new TestRemote(_directory.Combine("other"));
        _remote.Commit("a.txt", "1\n");
        _remote.Commit("a.txt", "2\n", "Bob", "bob@example.com");
        otherRemote.Commit("b.txt", "1\n");
        var deleted = await _database.AddRepositoryAsync(_remote.Path);
        var kept = await _database.AddRepositoryAsync(otherRemote.Path);
        await SyncAsync(deleted);
        await SyncAsync(kept);

        await _synchronizer.DeleteAsync(deleted, default);

        Assert.Empty(await _database.GetCommitsAsync(deleted));
        Assert.Single(await _database.GetCommitsAsync(kept));
        Assert.Equal(["ada@example.com"], await GetContributorEmailsAsync());
        Assert.False(Directory.Exists(_database.BaliseOptions.GetClonePath(deleted)));
        Assert.True(Directory.Exists(_database.BaliseOptions.GetClonePath(kept)));
    }

    [Fact]
    public async Task Links_survive_a_new_analysis_and_new_commits()
    {
        var id = await _database.AddRepositoryAsync(_remote.Path);
        _remote.Commit("a.txt", "1\n");
        _remote.Commit("a.txt", "2\n", "Ada", "ada@home.example");
        await SyncAsync(id);
        await LinkAsync("ada@home.example", "ada@example.com");

        _database.BaliseOptions.ExcludedFilePatterns.Add("**/generated.txt");
        _remote.Commit("a.txt", "3\n", "Ada", "ada@home.example");
        await SyncAsync(id);

        await AssertLinkedAsync("ada@home.example", "ada@example.com");
    }

    [Theory]
    [InlineData("ada@example.com", "ada@home.example")]
    [InlineData("ada@home.example", "ada@example.com")]
    public async Task Linked_identities_stay_until_none_of_them_has_commits(string removed, string kept)
    {
        using var otherRemote = new TestRemote(_directory.Combine("other"));
        _remote.Commit("a.txt", "1\n", "Ada", removed);
        otherRemote.Commit("b.txt", "1\n", "Ada", kept);
        var first = await _database.AddRepositoryAsync(_remote.Path);
        var second = await _database.AddRepositoryAsync(otherRemote.Path);
        await SyncAsync(first);
        await SyncAsync(second);
        await LinkAsync("ada@home.example", "ada@example.com");

        await _synchronizer.DeleteAsync(first, default);
        await AssertLinkedAsync("ada@home.example", "ada@example.com");

        await _synchronizer.DeleteAsync(second, default);
        Assert.Empty(await GetContributorEmailsAsync());
    }

    [Fact]
    public async Task Linked_identities_stay_when_only_another_linked_identity_has_commits()
    {
        using var otherRemote = new TestRemote(_directory.Combine("other"));
        _remote.Commit("a.txt", "1\n");
        _remote.Commit("a.txt", "2\n", "Ada", "ada@home.example");
        otherRemote.Commit("b.txt", "1\n", "Ada", "ada@old.example");
        var first = await _database.AddRepositoryAsync(_remote.Path);
        await SyncAsync(first);
        await SyncAsync(await _database.AddRepositoryAsync(otherRemote.Path));
        await LinkAsync("ada@home.example", "ada@example.com");
        await LinkAsync("ada@old.example", "ada@example.com");

        await _synchronizer.DeleteAsync(first, default);

        await AssertLinkedAsync("ada@home.example", "ada@example.com");
        await AssertLinkedAsync("ada@old.example", "ada@example.com");
    }

    [Fact]
    public async Task Exclusion_and_links_survive_removing_and_adding_a_repository_again()
    {
        _remote.Commit("a.txt", "1\n");
        _remote.Commit("a.txt", "2\n", "Ada", "ada@home.example");
        var id = await _database.AddRepositoryAsync(_remote.Path);
        await SyncAsync(id);
        await LinkAsync("ada@home.example", "ada@example.com");
        var contributors = new ContributorService(_database, _database.Writer);
        await contributors.SetExcludedAsync((await _database.GetCommitsAsync(id))[0].ContributorId, true);

        await _synchronizer.DeleteAsync(id, default);
        await SyncAsync(await _database.AddRepositoryAsync(_remote.Path));

        await AssertLinkedAsync("ada@home.example", "ada@example.com");
        Assert.Equal(["ada@example.com"], (await contributors.ListExcludedAsync()).Select(c => c.Email));
    }

    [Fact]
    public async Task Passes_the_decrypted_token_to_git()
    {
        GitRemote? received = null;
        var client = new FakeGitClient
        {
            OnFetch = (remote, _) =>
            {
                received = remote;
                return Task.CompletedTask;
            },
        };
        var id = await _database.AddRepositoryAsync("https://example.com/a", r =>
        {
            r.Username = "reader";
            r.ProtectedToken = _database.TokenProtector.Protect("secret");
        });

        await CreateSynchronizer(client).SyncAsync(id, null, default);

        Assert.Equal(new GitRemote("https://example.com/a", "reader", "secret"), received);
        Assert.DoesNotContain("secret", received!.ToString());
    }

    public void Dispose()
    {
        _remote.Dispose();
        _directory.Dispose();
    }

    private RepositorySynchronizer CreateSynchronizer(IGitClient client) =>
        new(_database, _database.Writer, client, _database.TokenProtector, Options.Create(_database.BaliseOptions));

    private Task SyncAsync(int id) => _synchronizer.SyncAsync(id, null, default);

    private async Task LinkAsync(string email, string primaryEmail)
    {
        await using var context = _database.CreateDbContext();
        var ids = await context.Contributors.ToDictionaryAsync(c => c.Email, c => c.Id);
        await new ContributorService(_database, _database.Writer).LinkAsync(ids[email], ids[primaryEmail]);
    }

    private async Task AssertLinkedAsync(string email, string primaryEmail)
    {
        await using var context = _database.CreateDbContext();
        var contributors = await context.Contributors.ToDictionaryAsync(c => c.Email);
        Assert.Equal(contributors[primaryEmail].Id, contributors[email].PrimaryContributorId);
        Assert.Null(contributors[primaryEmail].PrimaryContributorId);
    }

    private async Task<List<string>> GetContributorEmailsAsync()
    {
        await using var context = _database.CreateDbContext();
        return await context.Contributors.Select(c => c.Email).ToListAsync();
    }
}
