using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text.Json;
using Balise.Core.Entities;
using Balise.Core.Git;

namespace Balise.Core.Providers;

/// <summary>Reads pull requests through the REST API of Bitbucket Cloud.</summary>
/// <param name="httpClient">Must not follow redirects.</param>
public sealed class BitbucketPullRequestProvider(HttpClient httpClient) : IPullRequestProvider
{
    private const string Host = "bitbucket.org";
    private static readonly Uri ApiRoot = new("https://api.bitbucket.org/2.0/");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public GitProvider Provider => GitProvider.Bitbucket;

    // The most that Bitbucket allows for pull requests.
    public int PageSize => 50;

    public bool Supports(string repositoryUrl) => FindPath(repositoryUrl) is not null;

    public async Task<IReadOnlyList<ProviderPullRequest>> ListUpdatedAsync(
        GitRemote remote, DateTime since, CancellationToken cancellationToken)
    {
        // Without a state in the filter, Bitbucket returns all states. It ignores the "state" parameter next to "q".
        var time = since.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'+00:00'", CultureInfo.InvariantCulture);
        var query = $"q={Uri.EscapeDataString($"updated_on >= {time}")}&sort=updated_on&pagelen={PageSize}"
            + "&fields=values.id,values.title,values.state,values.author,values.created_on,values.updated_on"
            + ",values.merge_commit.date";
        var page = await GetAsync<Page<PullRequestJson>>(remote, CreateUri(remote, "", query), cancellationToken);
        return page.Values.Select(p => new ProviderPullRequest(
            p.Id,
            p.Title ?? "",
            $"https://{Host}/{FindPath(remote.Url)}/pull-requests/{p.Id}",
            p.State switch
            {
                "OPEN" => PullRequestState.Open,
                "MERGED" => PullRequestState.Merged,
                _ => PullRequestState.Declined,
            },
            ToUser(p.Author),
            p.CreatedOn.UtcDateTime,
            p.UpdatedOn.UtcDateTime,
            p.MergeCommit?.Date?.UtcDateTime)).ToList();
    }

    public async Task<IReadOnlyList<ProviderCommit>> ListCommitsAsync(
        GitRemote remote, int number, CancellationToken cancellationToken)
    {
        var uri = CreateUri(
            remote, $"/{number}/commits", $"pagelen={PageSize}&fields=next,values.hash,values.date,values.author");
        var commits = await GetAllAsync<CommitJson>(remote, uri, cancellationToken);
        return commits
            .Where(c => c.Date is not null)
            .Select(c => new ProviderCommit(
                c.Hash, c.Date!.Value.UtcDateTime, ParseEmail(c.Author?.Raw), ToUser(c.Author?.User)))
            .ToList();
    }

    public async Task<ProviderActivity> ReadActivityAsync(
        GitRemote remote, int number, CancellationToken cancellationToken)
    {
        var uri = CreateUri(remote, $"/{number}/activity", $"pagelen={PageSize}");
        var events = await GetAllAsync<ActivityJson>(remote, uri, cancellationToken);

        // Every update holds the state at that moment, so transitions follow from consecutive updates.
        var updates = events.Select(e => e.Update).OfType<UpdateJson>().OrderBy(u => u.Date).ToList();
        DateTime? readyAt = null;
        foreach (var (previous, current) in updates.Zip(updates.Skip(1)))
        {
            if (previous.Draft && !current.Draft)
            {
                readyAt = current.Date.UtcDateTime;
            }
        }

        var reviews = events
            .Select(e => e switch
            {
                { Comment: { Pending: false } comment } => ToReview(comment.User, ReviewKind.Comment, comment.CreatedOn),
                { Approval: { } approval } => ToReview(approval.User, ReviewKind.Approval, approval.Date),
                { ChangesRequested: { } request } => ToReview(request.User, ReviewKind.ChangesRequested, request.Date),
                _ => null,
            })
            .OfType<ProviderReview>()
            .OrderBy(r => r.SubmittedAt)
            .ToList();
        return new ProviderActivity(
            readyAt, updates.Find(u => u.State == "MERGED")?.Date.UtcDateTime, reviews);
    }

    /// <summary>Returns the workspace and repository of a clone URL, or null when Bitbucket Cloud does not host it.</summary>
    private static string? FindPath(string repositoryUrl)
    {
        if (!Uri.TryCreate(repositoryUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var path = uri.AbsolutePath.Trim('/');
        path = path.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? path[..^4] : path;
        return path.Split('/') is [{ Length: > 0 }, { Length: > 0 }] ? path : null;
    }

    private static Uri CreateUri(GitRemote remote, string path, string query)
    {
        var repository = FindPath(remote.Url)
            ?? throw new ProviderException("The URL does not point to a Bitbucket repository.");
        return new Uri(ApiRoot, $"repositories/{repository}/pullrequests{path}?{query}");
    }

    private async Task<List<T>> GetAllAsync<T>(GitRemote remote, Uri uri, CancellationToken cancellationToken)
    {
        var values = new List<T>();
        for (var next = uri; next is not null;)
        {
            var page = await GetAsync<Page<T>>(remote, next, cancellationToken);
            values.AddRange(page.Values);
            next = page.Next;
        }

        return values;
    }

    private async Task<T> GetAsync<T>(GitRemote remote, Uri uri, CancellationToken cancellationToken)
    {
        // Links to next pages come from the response. The token must not go anywhere else.
        if (uri.Scheme != Uri.UriSchemeHttps || uri.Host != ApiRoot.Host)
        {
            throw new ProviderException("Bitbucket returned a link to an unexpected address.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (remote.Token is not null)
        {
            // Accepted for API tokens and access tokens alike, without the email address of the account.
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", remote.Token);
        }

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new ProviderException(Describe(response.StatusCode));
            }

            return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
                ?? throw new ProviderException("Bitbucket returned an unexpected response.");
        }
        catch (JsonException exception)
        {
            throw new ProviderException("Bitbucket returned an unexpected response.", exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new ProviderException("Bitbucket could not be reached.", exception);
        }
    }

    private static string Describe(HttpStatusCode status) => status switch
    {
        HttpStatusCode.TooManyRequests =>
            "The request limit of Bitbucket was reached. The import continues at the next sync.",
        HttpStatusCode.Unauthorized => "Bitbucket did not accept the access token.",
        HttpStatusCode.Forbidden or HttpStatusCode.NotFound =>
            "No access to pull requests. The access token needs the scope read:pullrequest:bitbucket.",
        _ => $"Bitbucket returned an error ({(int)status}).",
    };

    // Users that no longer exist are left out by Bitbucket.
    private static ProviderReview? ToReview(UserJson? user, ReviewKind kind, DateTimeOffset date) =>
        ToUser(user) is { } reviewer ? new ProviderReview(reviewer, kind, date.UtcDateTime) : null;

    private static ProviderUser? ToUser(UserJson? user) => user?.Uuid is { Length: > 0 } id
        ? new ProviderUser(id, user.DisplayName ?? user.Nickname ?? id, user.Type == "app_user")
        : null;

    private static string? ParseEmail(string? author) =>
        MailAddress.TryCreate(author, out var address) ? address.Address.ToLowerInvariant() : null;

    private sealed record Page<T>(List<T> Values, Uri? Next);

    private sealed record UserJson(string? Uuid, string? DisplayName, string? Nickname, string? Type);

    private sealed record MergeCommitJson(DateTimeOffset? Date);

    private sealed record PullRequestJson(
        int Id,
        string? Title,
        string? State,
        UserJson? Author,
        DateTimeOffset CreatedOn,
        DateTimeOffset UpdatedOn,
        MergeCommitJson? MergeCommit);

    private sealed record CommitJson(string Hash, DateTimeOffset? Date, CommitAuthorJson? Author);

    private sealed record CommitAuthorJson(string? Raw, UserJson? User);

    private sealed record ActivityJson(
        UpdateJson? Update, CommentJson? Comment, DecisionJson? Approval, DecisionJson? ChangesRequested);

    private sealed record UpdateJson(string? State, bool Draft, DateTimeOffset Date);

    private sealed record CommentJson(UserJson? User, DateTimeOffset CreatedOn, bool Pending);

    private sealed record DecisionJson(UserJson? User, DateTimeOffset Date);
}
