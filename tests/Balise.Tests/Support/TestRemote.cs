using LibGit2Sharp;

namespace Balise.Tests.Support;

/// <summary>A git repository on disk that takes the place of a remote server.</summary>
public sealed class TestRemote : IDisposable
{
    private readonly Repository _repository;

    public TestRemote(string path)
    {
        Path = path;
        Repository.Init(path);
        _repository = new Repository(path);
        _repository.Refs.UpdateTarget("HEAD", "refs/heads/main");
    }

    public string Path { get; }

    public string Commit(
        string file, string content, string name = "Ada", string email = "ada@example.com", DateTimeOffset? when = null) =>
        Commit(new Dictionary<string, byte[]> { [file] = System.Text.Encoding.UTF8.GetBytes(content) }, name, email, when);

    public string Commit(
        Dictionary<string, byte[]> files, string name = "Ada", string email = "ada@example.com", DateTimeOffset? when = null)
    {
        foreach (var (file, content) in files)
        {
            var fullPath = System.IO.Path.Combine(Path, file);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fullPath)!);
            File.WriteAllBytes(fullPath, content);
            Commands.Stage(_repository, file);
        }

        return CommitStaged(name, email, when);
    }

    public string Rename(string from, string to)
    {
        Commands.Move(_repository, from, to);
        return CommitStaged("Ada", "ada@example.com", null);
    }

    public void Checkout(string branch, bool create = false)
    {
        if (create)
        {
            _repository.CreateBranch(branch);
        }

        Commands.Checkout(_repository, branch);
    }

    public string Merge(string branch)
    {
        var signature = new Signature("Ada", "ada@example.com", DateTimeOffset.UtcNow);
        var options = new MergeOptions { FastForwardStrategy = FastForwardStrategy.NoFastForward };
        return _repository.Merge(_repository.Branches[branch], signature, options).Commit.Sha;
    }

    /// <summary>Drops the most recent commits, as a force-push would.</summary>
    public void DropCommits(int count) =>
        _repository.Reset(ResetMode.Hard, _repository.Commits.Skip(count).First());

    public void Dispose() => _repository.Dispose();

    private string CommitStaged(string name, string email, DateTimeOffset? when)
    {
        var signature = new Signature(name, email, when ?? DateTimeOffset.UtcNow);
        return _repository.Commit("Change", signature, signature).Sha;
    }
}
