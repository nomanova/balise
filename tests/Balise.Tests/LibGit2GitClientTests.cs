using Balise.Core.Git;
using Balise.Tests.Support;

namespace Balise.Tests;

public sealed class LibGit2GitClientTests : IDisposable
{
    private static readonly LineCountFilter NoFilter = new([]);

    private readonly TemporaryDirectory _directory = new();
    private readonly LibGit2GitClient _client = new();
    private readonly TestRemote _remote;
    private readonly string _clone;

    public LibGit2GitClientTests()
    {
        _remote = new TestRemote(_directory.Combine("remote"));
        _clone = _directory.Combine("clone.git");
    }

    [Fact]
    public async Task Fetches_new_commits_into_an_existing_clone()
    {
        var first = _remote.Commit("a.txt", "1\n");
        Assert.Equal(new GitHead("main", first), await FetchAsync());

        var second = _remote.Commit("a.txt", "2\n");
        Assert.Equal(new GitHead("main", second), await FetchAsync());
        Assert.Equal([second, first], await _client.ListCommitsAsync(_clone, second, default));
    }

    [Fact]
    public async Task Follows_a_change_of_default_branch()
    {
        _remote.Commit("a.txt", "1\n");
        await FetchAsync();

        _remote.Checkout("develop", create: true);
        var tip = _remote.Commit("a.txt", "2\n");

        Assert.Equal(new GitHead("develop", tip), await FetchAsync());
    }

    [Fact]
    public async Task Repository_without_commits_has_no_head() => Assert.Null(await FetchAsync());

    [Fact]
    public async Task Leftovers_of_an_interrupted_clone_are_replaced()
    {
        var tip = _remote.Commit("a.txt", "1\n");
        Directory.CreateDirectory(_clone);
        await File.WriteAllTextAsync(Path.Combine(_clone, "partial"), "");

        Assert.Equal(tip, (await FetchAsync())?.Sha);
    }

    [Fact]
    public async Task Leftovers_of_an_interrupted_fetch_are_removed()
    {
        _remote.Commit("a.txt", "1\n");
        await FetchAsync();
        var leftover = Path.Combine(_clone, "objects", "pack", "pack_git2_0123456789abcdef");
        await File.WriteAllTextAsync(leftover, "");

        await FetchAsync();

        Assert.False(File.Exists(leftover));
    }

    [Fact]
    public async Task Missing_repository_is_reported_as_git_exception()
    {
        var remote = new GitRemote(_directory.Combine("missing"));

        await Assert.ThrowsAsync<GitException>(() => _client.FetchAsync(remote, _clone, default));
    }

    [Fact]
    public async Task Counts_changed_lines()
    {
        var root = _remote.Commit("a.txt", "1\n2\n3\n");
        var change = _remote.Commit("a.txt", "1\ntwo\n3\n4\n");

        var commits = await ReadAsync(NoFilter, root, change);

        Assert.Equal((3, 0, 1), Counts(commits[0]));
        Assert.Equal((2, 1, 1), Counts(commits[1]));
    }

    [Fact]
    public async Task Excluded_and_binary_files_do_not_count_towards_lines()
    {
        var sha = _remote.Commit(new Dictionary<string, byte[]>
        {
            ["code.js"] = "a\n"u8.ToArray(),
            ["package-lock.json"] = "1\n2\n"u8.ToArray(),
            ["web/package-lock.json"] = "1\n2\n3\n"u8.ToArray(),
            ["image.png"] = [0, 1, 2, 10, 0, 10],
        });

        var commits = await ReadAsync(new LineCountFilter(["**/package-lock.json"]), sha);

        Assert.Equal((1, 0, 4), Counts(commits[0]));
    }

    [Fact]
    public async Task Renaming_a_file_changes_no_lines()
    {
        _remote.Commit("old.txt", "1\n2\n3\n4\n5\n");
        var rename = _remote.Rename("old.txt", "new.txt");

        Assert.Equal((0, 0, 1), Counts((await ReadAsync(NoFilter, rename))[0]));
    }

    [Fact]
    public async Task Merge_commits_are_marked_and_have_no_lines()
    {
        _remote.Commit("a.txt", "1\n");
        _remote.Checkout("feature", create: true);
        _remote.Commit("b.txt", "1\n");
        _remote.Checkout("main");
        var merge = _remote.Merge("feature");

        var commit = (await ReadAsync(NoFilter, merge))[0];

        Assert.True(commit.IsMerge);
        Assert.Equal((0, 0, 0), Counts(commit));
        Assert.Equal(3, (await _client.ListCommitsAsync(_clone, merge, default)).Count);
    }

    [Fact]
    public async Task Reads_files_from_the_root()
    {
        var sha = _remote.Commit(".mailmap", "Ada <ada@example.com>\n");
        await FetchAsync();

        Assert.Equal("Ada <ada@example.com>\n", await _client.ReadFileAsync(_clone, sha, ".mailmap", default));
        Assert.Null(await _client.ReadFileAsync(_clone, sha, "missing", default));
    }

    public void Dispose()
    {
        _remote.Dispose();
        _directory.Dispose();
    }

    private static (int, int, int) Counts(GitCommit commit) =>
        (commit.LinesAdded, commit.LinesRemoved, commit.FilesChanged);

    private Task<GitHead?> FetchAsync() => _client.FetchAsync(new GitRemote(_remote.Path), _clone, default);

    private async Task<IReadOnlyList<GitCommit>> ReadAsync(LineCountFilter filter, params string[] shas)
    {
        await FetchAsync();
        return await _client.ReadCommitsAsync(_clone, shas, filter, default);
    }
}
