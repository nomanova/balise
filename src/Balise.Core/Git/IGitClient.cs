namespace Balise.Core.Git;

/// <summary>Reads git history through a local bare clone.</summary>
public interface IGitClient
{
    /// <summary>
    /// Brings the local clone up to date with the remote's default branch, creating it when needed.
    /// Returns null when the remote has no commits.
    /// </summary>
    Task<GitHead?> FetchAsync(GitRemote remote, string clonePath, CancellationToken cancellationToken);

    /// <summary>Lists all commits reachable from <paramref name="sha"/>, newest first.</summary>
    Task<IReadOnlyList<string>> ListCommitsAsync(string clonePath, string sha, CancellationToken cancellationToken);

    /// <summary>Reads the commits with their line counts, in the order given.</summary>
    Task<IReadOnlyList<GitCommit>> ReadCommitsAsync(
        string clonePath, IReadOnlyList<string> shas, LineCountFilter filter, CancellationToken cancellationToken);

    /// <summary>Reads a text file from the root of the given commit, or null when it does not exist.</summary>
    Task<string?> ReadFileAsync(string clonePath, string sha, string path, CancellationToken cancellationToken);
}
