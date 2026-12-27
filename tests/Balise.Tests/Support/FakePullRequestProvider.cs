using Balise.Core.Entities;
using Balise.Core.Git;
using Balise.Core.Providers;

namespace Balise.Tests.Support;

/// <summary>Serves pull requests from memory, and records which details are requested.</summary>
public sealed class FakePullRequestProvider : IPullRequestProvider
{
    public const string RepositoryUrl = "https://bitbucket.org/team/web.git";

    public List<ProviderPullRequest> PullRequests { get; } = [];

    public Dictionary<int, IReadOnlyList<ProviderCommit>> Commits { get; } = [];

    public Dictionary<int, ProviderActivity> Activities { get; } = [];

    public List<string> Requests { get; } = [];

    /// <summary>Runs before every page. Can fail, or change the pull requests as if someone updated them.</summary>
    public Action OnList { get; set; } = () => { };

    public Action<int> OnDetails { get; set; } = _ => { };

    public GitProvider Provider => GitProvider.Bitbucket;

    public int PageSize { get; set; } = 2;

    public bool Supports(string repositoryUrl) => repositoryUrl == RepositoryUrl;

    public Task<IReadOnlyList<ProviderPullRequest>> ListUpdatedAsync(
        GitRemote remote, DateTime since, CancellationToken cancellationToken)
    {
        OnList();
        return Task.FromResult<IReadOnlyList<ProviderPullRequest>>(PullRequests
            .Where(p => p.UpdatedAt >= since).OrderBy(p => p.UpdatedAt).ThenBy(p => p.Number).Take(PageSize).ToList());
    }

    public Task<IReadOnlyList<ProviderCommit>> ListCommitsAsync(
        GitRemote remote, int number, CancellationToken cancellationToken)
    {
        Requests.Add($"commits {number}");
        OnDetails(number);
        return Task.FromResult(Commits.GetValueOrDefault(number, []));
    }

    public Task<ProviderActivity> ReadActivityAsync(GitRemote remote, int number, CancellationToken cancellationToken)
    {
        Requests.Add($"activity {number}");
        return Task.FromResult(Activities.GetValueOrDefault(number, new ProviderActivity(null, null, [])));
    }
}
