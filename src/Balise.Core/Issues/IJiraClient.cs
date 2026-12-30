using Balise.Core.Providers;

namespace Balise.Core.Issues;

/// <param name="Token">Plain text. Never log or display it.</param>
public sealed record JiraSite(string CloudId, string Email, string Token)
{
    public override string ToString() => $"{nameof(JiraSite)} {{ CloudId = {CloudId} }}";
}

public sealed record JiraIssue(
    string Id, string Key, string Type, string Status, DateTime CreatedAt, DateTime UpdatedAt);

public sealed record JiraStatusChange(string IssueId, string From, string To, DateTime ChangedAt);

/// <summary>Reads issues from Jira Cloud.</summary>
/// <remarks>All methods throw a <see cref="ProviderException"/> when Jira cannot be read.</remarks>
public interface IJiraClient
{
    /// <summary>The most issues that can be read at once.</summary>
    int MaxIssues { get; }

    /// <summary>Finds the ID of a site from its address.</summary>
    Task<string> FindCloudIdAsync(string siteUrl, CancellationToken cancellationToken);

    /// <summary>Checks that the account and token are accepted.</summary>
    Task CheckAccessAsync(JiraSite site, CancellationToken cancellationToken);

    /// <summary>
    /// Reads issues by key. Leaves out issues that do not exist or that the account cannot see. An issue that has
    /// moved is returned with its new key.
    /// </summary>
    Task<IReadOnlyList<JiraIssue>> ReadIssuesAsync(
        JiraSite site, IReadOnlyCollection<string> keys, CancellationToken cancellationToken);

    /// <summary>Reads all status changes of issues, by ID. The oldest come first.</summary>
    Task<IReadOnlyList<JiraStatusChange>> ReadStatusChangesAsync(
        JiraSite site, IReadOnlyCollection<string> issueIds, CancellationToken cancellationToken);
}
