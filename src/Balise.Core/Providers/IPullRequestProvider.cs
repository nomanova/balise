using Balise.Core.Entities;
using Balise.Core.Git;

namespace Balise.Core.Providers;

/// <summary>Reads pull requests from the server that hosts a repository.</summary>
public interface IPullRequestProvider
{
    GitProvider Provider { get; }

    /// <summary>Whether this provider hosts the repository with this clone URL.</summary>
    bool Supports(string repositoryUrl);

    /// <summary>
    /// Lists the pull requests in any state that were updated at or after a time, least recently updated first.
    /// Returns at most <see cref="PageSize"/>; fewer means that there are no more. A provider that does not tell when
    /// open pull requests were updated leaves them out, and gives the closing time of the others as update time.
    /// </summary>
    Task<IReadOnlyList<ProviderPullRequest>> ListUpdatedAsync(
        GitRemote remote, DateTime since, CancellationToken cancellationToken);

    /// <summary>
    /// Lists the commits of a pull request. After a merge these can be the resulting commits instead of the original.
    /// </summary>
    Task<IReadOnlyList<ProviderCommit>> ListCommitsAsync(
        GitRemote remote, int number, CancellationToken cancellationToken);

    Task<ProviderActivity> ReadActivityAsync(GitRemote remote, int number, CancellationToken cancellationToken);

    int PageSize { get; }
}
