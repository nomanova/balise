using Balise.Core.Issues;

namespace Balise.Tests.Support;

/// <summary>Serves issues from memory, and records which are requested.</summary>
public sealed class FakeJiraClient : IJiraClient
{
    public List<JiraIssue> Issues { get; } = [];

    public List<JiraStatusChange> Changes { get; } = [];

    public List<string> Requests { get; } = [];

    /// <summary>The site and account of the last access check.</summary>
    public JiraSite? CheckedSite { get; private set; }

    public Action OnCheck { get; set; } = () => { };

    public Action OnRead { get; set; } = () => { };

    public int MaxIssues { get; set; } = 2;

    public Task<string> FindCloudIdAsync(string siteUrl, CancellationToken cancellationToken) =>
        Task.FromResult($"id of {siteUrl}");

    public Task CheckAccessAsync(JiraSite site, CancellationToken cancellationToken)
    {
        CheckedSite = site;
        OnCheck();
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<JiraIssue>> ReadIssuesAsync(
        JiraSite site, IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        Requests.Add($"issues {string.Join(' ', keys.Order())}");
        OnRead();
        return Task.FromResult<IReadOnlyList<JiraIssue>>(Issues.Where(i => keys.Contains(i.Key)).ToList());
    }

    public Task<IReadOnlyList<JiraStatusChange>> ReadStatusChangesAsync(
        JiraSite site, IReadOnlyCollection<string> issueIds, CancellationToken cancellationToken)
    {
        Requests.Add($"changes {string.Join(' ', issueIds.Order())}");
        return Task.FromResult<IReadOnlyList<JiraStatusChange>>(
            Changes.Where(c => issueIds.Contains(c.IssueId)).OrderBy(c => c.ChangedAt).ToList());
    }
}
