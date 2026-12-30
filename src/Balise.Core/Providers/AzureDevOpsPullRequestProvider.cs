using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Balise.Core.Entities;
using Balise.Core.Git;

namespace Balise.Core.Providers;

/// <summary>Reads closed pull requests through the REST API of Azure DevOps Services.</summary>
/// <remarks>
/// Azure DevOps does not tell when an open pull request was updated, so those are left out. Nothing is lost by that:
/// unlike Bitbucket, it keeps the original commits after a squash.
/// </remarks>
/// <param name="httpClient">Must not follow redirects.</param>
public sealed class AzureDevOpsPullRequestProvider(HttpClient httpClient) : IPullRequestProvider
{
    private const string Host = "dev.azure.com";
    private const string FormerHostSuffix = ".visualstudio.com";
    private const string ApiVersion = "api-version=7.1";
    private const int RequestSize = 200;

    // The identity descriptors of build services and service principals.
    private static readonly string[] AppDescriptors = ["svc.", "s2s.", "aadsp."];

    private readonly ProviderApi _api = new(
        httpClient,
        "Azure DevOps",
        Host,
        "pull requests",
        "Code (Read)",
        new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public GitProvider Provider => GitProvider.AzureDevOps;

    // The API returns the most recently closed first, so the complete list is needed to start with the oldest.
    public int PageSize => int.MaxValue;

    public bool Supports(string repositoryUrl) => FindRepository(repositoryUrl) is not null;

    public async Task<IReadOnlyList<ProviderPullRequest>> ListUpdatedAsync(
        GitRemote remote, DateTime since, CancellationToken cancellationToken)
    {
        var time = since.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
        var filter = "searchCriteria.status=all&searchCriteria.queryTimeRangeType=closed"
            + $"&searchCriteria.minTime={Uri.EscapeDataString(time)}&$top={RequestSize}&{ApiVersion}";

        // One that is closed in the meantime shifts the others to a later page, where they are seen again.
        var pullRequests = new Dictionary<int, PullRequestJson>();
        for (var skip = 0; ;)
        {
            var page = await GetAsync<PullRequestJson>(
                remote, CreateUri(remote, "", $"{filter}&$skip={skip}"), cancellationToken);
            foreach (var pullRequest in page.Values)
            {
                pullRequests[pullRequest.PullRequestId] = pullRequest;
            }

            if (page.Values.Count == 0)
            {
                break;
            }

            skip += page.Values.Count;
        }

        var repository = FindRepository(remote.Url)!;
        return pullRequests.Values
            .Where(p => p.ClosedDate is not null && p.Status is "completed" or "abandoned")
            .Select(p => (Source: p, ClosedAt: p.ClosedDate!.Value.UtcDateTime))
            .OrderBy(p => p.ClosedAt)
            .ThenBy(p => p.Source.PullRequestId)
            .Select(p => new ProviderPullRequest(
                p.Source.PullRequestId,
                p.Source.Title ?? "",
                $"https://{Host}/{repository.Project}/_git/{repository.Name}/pullrequest/{p.Source.PullRequestId}",
                p.Source.Status == "completed" ? PullRequestState.Merged : PullRequestState.Declined,
                ToUser(p.Source.CreatedBy),
                p.Source.CreationDate.UtcDateTime,
                UpdatedAt: p.ClosedAt,
                MergedAt: p.Source.Status == "completed" ? p.ClosedAt : null))
            .ToList();
    }

    public async Task<IReadOnlyList<ProviderCommit>> ListCommitsAsync(
        GitRemote remote, int number, CancellationToken cancellationToken)
    {
        var commits = new List<ProviderCommit>();
        string? continuation = null;
        do
        {
            var query = $"$top={RequestSize}&{ApiVersion}"
                + (continuation is null ? "" : $"&continuationToken={Uri.EscapeDataString(continuation)}");
            var page = await GetAsync<CommitJson>(
                remote, CreateUri(remote, $"/{number}/commits", query), cancellationToken);

            // Commits do not name the account of the author, only the email address.
            commits.AddRange(page.Values
                .Where(c => c.Author?.Date is not null)
                .Select(c => new ProviderCommit(
                    c.CommitId, c.Author!.Date!.Value.UtcDateTime, c.Author.Email?.ToLowerInvariant(), null)));
            continuation = page.Continuation;
        }
        while (continuation is not null);

        return commits;
    }

    public async Task<ProviderActivity> ReadActivityAsync(
        GitRemote remote, int number, CancellationToken cancellationToken)
    {
        var threads = (await GetAsync<ThreadJson>(
            remote, CreateUri(remote, $"/{number}/threads", ApiVersion), cancellationToken)).Values;

        var readyAt = threads
            .Where(t => t.GetProperty("CodeReviewThreadType") == "IsDraftUpdate"
                && t.GetProperty("CodeReviewIsDraftNowSet") == "0")
            .Max(t => t.PublishedDate?.UtcDateTime);
        var reviews = threads.SelectMany(ReadReviews).OrderBy(r => r.SubmittedAt).ToList();
        return new ProviderActivity(readyAt, MergedAt: null, reviews);
    }

    /// <summary>Votes and other events are recorded as threads too, with comments of the type "system".</summary>
    private static IEnumerable<ProviderReview> ReadReviews(ThreadJson thread)
    {
        if (thread.GetProperty("CodeReviewThreadType") == "VoteUpdate")
        {
            ReviewKind? kind = thread.GetProperty("CodeReviewVoteResult") switch
            {
                "10" or "5" => ReviewKind.Approval,
                "-5" or "-10" => ReviewKind.ChangesRequested,
                _ => null, // The vote was withdrawn.
            };
            return kind is { } vote && FindVoter(thread) is { } voter && thread.PublishedDate is { } votedAt
                ? [new ProviderReview(voter, vote, votedAt.UtcDateTime)]
                : [];
        }

        return (thread.Comments ?? [])
            .Where(c => c is { CommentType: "text", PublishedDate: not null })
            .Select(c => (Author: ToUser(c.Author), Date: c.PublishedDate!.Value.UtcDateTime))
            .Where(c => c.Author is not null)
            .Select(c => new ProviderReview(c.Author!, ReviewKind.Comment, c.Date));
    }

    /// <summary>Finds who voted. Older threads name the person themselves, newer ones refer to a list.</summary>
    private static ProviderUser? FindVoter(ThreadJson thread)
    {
        if (thread.GetProperty("CodeReviewVotedByIdentity") is { } key
            && thread.Identities?.GetValueOrDefault(key) is { } identity)
        {
            return ToUser(identity);
        }

        return thread.GetProperty("CodeReviewVotedByTfId") is { Length: > 0 } id
            ? new ProviderUser(id, thread.GetProperty("CodeReviewVotedByDisplayName") ?? id, false)
            : ToUser(thread.Comments?.FirstOrDefault()?.Author);
    }

    /// <summary>
    /// Finds the organisation with the project, and the repository, of a clone URL. Both are still escaped. Returns
    /// null when Azure DevOps Services does not host it.
    /// </summary>
    private static Repository? FindRepository(string repositoryUrl)
    {
        if (!Uri.TryCreate(repositoryUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        var path = uri.AbsolutePath.Trim('/').Split('/').ToList();
        if (uri.Host.EndsWith(FormerHostSuffix, StringComparison.OrdinalIgnoreCase))
        {
            if (path[0].Equals("DefaultCollection", StringComparison.OrdinalIgnoreCase))
            {
                path.RemoveAt(0);
            }

            path.Insert(0, uri.Host[..^FormerHostSuffix.Length]);
        }
        else if (!uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return path switch
        {
            [{ Length: > 0 } organization, { Length: > 0 } project, "_git", { Length: > 0 } name] =>
                new Repository($"{organization}/{project}", name),

            // The project is left out when the repository has the same name.
            [{ Length: > 0 } organization, "_git", { Length: > 0 } name] =>
                new Repository($"{organization}/{name}", name),
            _ => null,
        };
    }

    private static Uri CreateUri(GitRemote remote, string path, string query)
    {
        var repository = FindRepository(remote.Url)
            ?? throw new ProviderException("The URL does not point to an Azure DevOps repository.");
        return new Uri(
            $"https://{Host}/{repository.Project}/_apis/git/repositories/{repository.Name}/pullrequests{path}?{query}");
    }

    private async Task<(List<T> Values, string? Continuation)> GetAsync<T>(
        GitRemote remote, Uri uri, CancellationToken cancellationToken)
    {
        var authorization = remote.Token is null
            ? null
            : new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($":{remote.Token}")));
        var (page, headers) = await _api.GetAsync<Page<T>>(uri, authorization, cancellationToken);
        var continuation = headers.TryGetValues("x-ms-continuationtoken", out var values) ? values.First() : null;
        return (page.Value, string.IsNullOrEmpty(continuation) ? null : continuation);
    }

    private static ProviderUser? ToUser(IdentityJson? identity) => identity?.Id is { Length: > 0 } id
        ? new ProviderUser(
            id,
            identity.DisplayName ?? id,
            AppDescriptors.Any(d => identity.Descriptor?.StartsWith(d, StringComparison.Ordinal) == true),
            identity.UniqueName?.Contains('@') == true ? identity.UniqueName.ToLowerInvariant() : null)
        : null;

    private sealed record Repository(string Project, string Name);

    private sealed record Page<T>(List<T> Value);

    private sealed record IdentityJson(string? Id, string? DisplayName, string? UniqueName, string? Descriptor);

    private sealed record PullRequestJson(
        int PullRequestId,
        string? Title,
        string? Status,
        IdentityJson? CreatedBy,
        DateTimeOffset CreationDate,
        DateTimeOffset? ClosedDate);

    private sealed record CommitJson(string CommitId, CommitAuthorJson? Author);

    private sealed record CommitAuthorJson(string? Email, DateTimeOffset? Date);

    private sealed record CommentJson(string? CommentType, IdentityJson? Author, DateTimeOffset? PublishedDate);

    private sealed record PropertyJson([property: JsonPropertyName("$value")] JsonElement Value);

    private sealed record ThreadJson(
        DateTimeOffset? PublishedDate,
        List<CommentJson>? Comments,
        Dictionary<string, PropertyJson>? Properties,
        Dictionary<string, IdentityJson>? Identities)
    {
        /// <summary>Reads a property as text. The same property can be a number or text.</summary>
        public string? GetProperty(string name) => Properties?.GetValueOrDefault(name)?.Value.ToString();
    }
}
