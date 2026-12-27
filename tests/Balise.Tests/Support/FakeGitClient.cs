using System.Collections.Concurrent;
using Balise.Core.Git;

namespace Balise.Tests.Support;

/// <summary>Serves empty repositories, with a hook to block or fail the fetch.</summary>
public sealed class FakeGitClient : IGitClient
{
    public ConcurrentQueue<string> Fetches { get; } = new();

    public Func<GitRemote, CancellationToken, Task> OnFetch { get; set; } = (_, _) => Task.CompletedTask;

    public async Task<GitHead?> FetchAsync(GitRemote remote, string clonePath, CancellationToken cancellationToken)
    {
        Fetches.Enqueue(remote.Url);
        await OnFetch(remote, cancellationToken);
        return null;
    }

    public Task<IReadOnlyList<string>> ListCommitsAsync(string clonePath, string sha, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task<IReadOnlyList<GitCommit>> ReadCommitsAsync(
        string clonePath, IReadOnlyList<string> shas, LineCountFilter filter, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<GitCommit>>([]);

    public Task<string?> ReadFileAsync(string clonePath, string sha, string path, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(null);
}
