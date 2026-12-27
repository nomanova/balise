using System.Net;
using Balise.Core.Entities;
using Balise.Core.Git;
using Balise.Core.Providers;
using Balise.Tests.Support;

namespace Balise.Tests;

public sealed class AzureDevOpsPullRequestProviderTests : IDisposable
{
    private const string Empty = """{"value": [], "count": 0}""";
    private static readonly GitRemote Remote = new("https://dev.azure.com/org/My%20Project/_git/web", "any", "secret");
    private static readonly ProviderUser Bob = new("bob-id", "Bob", false, "bob@example.com");

    private readonly StubHttpHandler _handler = new();
    private readonly HttpClient _httpClient;
    private readonly AzureDevOpsPullRequestProvider _provider;

    public AzureDevOpsPullRequestProviderTests()
    {
        _httpClient = new HttpClient(_handler);
        _provider = new AzureDevOpsPullRequestProvider(_httpClient);
    }

    [Theory]
    [InlineData("https://dev.azure.com/org/My%20Project/_git/web", "org/My%20Project/_apis/git/repositories/web")]
    [InlineData("https://dev.azure.com/org/_git/web", "org/web/_apis/git/repositories/web")]
    [InlineData("https://org.visualstudio.com/project/_git/web", "org/project/_apis/git/repositories/web")]
    [InlineData("https://org.visualstudio.com/DefaultCollection/project/_git/web", "org/project/_apis/git/repositories/web")]
    [InlineData("https://org.visualstudio.com/_git/web", "org/web/_apis/git/repositories/web")]
    public async Task Finds_the_repository_in_the_clone_url(string url, string expected)
    {
        _handler.Respond(Empty);

        Assert.True(_provider.Supports(url));
        await _provider.ListUpdatedAsync(new GitRemote(url), Utc(1, 0), default);

        var (uri, authorization) = Assert.Single(_handler.Requests);
        Assert.StartsWith($"https://dev.azure.com/{expected}/pullrequests?", uri.AbsoluteUri);
        Assert.Null(authorization);
    }

    [Theory]
    [InlineData("https://dev.azure.com/org/project")]
    [InlineData("https://dev.azure.com/org/project/_git")]
    [InlineData("https://dev.azure.com.example.com/org/project/_git/web")]
    [InlineData("https://visualstudio.com/project/_git/web")]
    [InlineData("https://bitbucket.org/team/web.git")]
    [InlineData("/tmp/remote")]
    public void Does_not_support_other_urls(string url) => Assert.False(_provider.Supports(url));

    [Fact]
    public async Task Lists_closed_pull_requests_from_all_pages_with_the_oldest_first()
    {
        // The second page repeats one, as happens when another is closed in the meantime.
        const string repeated = """
            {"pullRequestId": 8, "title": "Drop", "status": "abandoned", "createdBy": {"id": "svc-id", "displayName": "Build", "descriptor": "svc.abc", "uniqueName": "Build\\123"},
             "creationDate": "2026-06-01T10:00:00Z", "closedDate": "2026-06-03T10:00:00Z"}
            """;
        _handler.Respond($$"""
            {"value": [
              {"pullRequestId": 9, "title": "Add search", "status": "completed", "createdBy": {"id": "bob-id", "displayName": "Bob", "descriptor": "aad.abc", "uniqueName": "Bob@example.com"},
               "creationDate": "2026-06-02T10:00:00Z", "closedDate": "2026-06-04T10:00:00.1234567Z"},
              {{repeated}}]}
            """);
        _handler.Respond($$"""{"value": [{{repeated}}]}""");
        _handler.Respond(Empty);

        var result = await _provider.ListUpdatedAsync(Remote, Utc(1, 0), default);

        const string url = "https://dev.azure.com/org/My%20Project/_git/web/pullrequest/";
        var closedAt = Utc(4, 10).AddTicks(1234567);
        Assert.Equal(
            [
                new ProviderPullRequest(
                    8, "Drop", url + "8", PullRequestState.Declined, new ProviderUser("svc-id", "Build", true),
                    Utc(1, 10), Utc(3, 10), null),
                new ProviderPullRequest(9, "Add search", url + "9", PullRequestState.Merged, Bob, Utc(2, 10), closedAt, closedAt),
            ],
            result);
        Assert.Equal(3, _handler.Requests.Count);
        Assert.EndsWith("$skip=3", _handler.Requests[2].Uri.AbsoluteUri);
        var query = Uri.UnescapeDataString(_handler.Requests[0].Uri.Query);
        Assert.Contains("queryTimeRangeType=closed", query);
        Assert.Contains("minTime=2026-06-01T00:00:00.0000000Z", query);
        Assert.All(_handler.Requests, r => Assert.Equal("Basic OnNlY3JldA==", r.Authorization));
    }

    [Fact]
    public async Task Reads_the_author_dates_of_commits_from_all_pages()
    {
        _handler.Respond("""
            {"value": [{"commitId": "b", "author": {"name": "Ada", "email": "ADA@example.com", "date": "2026-06-02T10:00:00Z"},
                        "committer": {"date": "2026-06-05T10:00:00Z"}}]}
            """, HttpStatusCode.OK, ("x-ms-continuationtoken", "b:a"));
        _handler.Respond("""
            {"value": [{"commitId": "a", "author": {"name": "Ada", "email": null, "date": "2026-06-01T10:00:00Z"}}]}
            """);

        var commits = await _provider.ListCommitsAsync(Remote, 9, default);

        Assert.Equal(
            [new ProviderCommit("b", Utc(2, 10), "ada@example.com", null), new ProviderCommit("a", Utc(1, 10), null, null)],
            commits);
        Assert.Contains("continuationToken=b%3Aa", _handler.Requests[1].Uri.AbsoluteUri);
    }

    [Fact]
    public async Task Reads_votes_comments_and_the_end_of_the_draft_from_threads()
    {
        const string identities = """
            "identities": {"1": {"id": "bob-id", "displayName": "Bob", "descriptor": "aad.abc", "uniqueName": "bob@example.com"}}
            """;
        const string system = """
            "comments": [{"commentType": "system", "publishedDate": "2026-06-09T10:00:00Z", "author": {"id": "tfs", "displayName": "TFS"}}]
            """;
        _handler.Respond($$$$"""
            {"value": [
              {"publishedDate": "2026-06-05T10:00:00Z", {{{{identities}}}}, {{{{system}}}},
               "properties": {"CodeReviewThreadType": {"$value": "VoteUpdate"}, "CodeReviewVoteResult": {"$value": "10"}, "CodeReviewVotedByIdentity": {"$value": "1"}}},
              {"publishedDate": "2026-06-04T12:00:00Z", {{{{identities}}}}, {{{{system}}}},
               "properties": {"CodeReviewThreadType": {"$value": "VoteUpdate"}, "CodeReviewVoteResult": {"$value": 0}, "CodeReviewVotedByIdentity": {"$value": "1"}}},
              {"publishedDate": "2026-06-04T10:00:00Z", {{{{system}}}},
               "properties": {"CodeReviewThreadType": {"$value": "VoteUpdate"}, "CodeReviewVoteResult": {"$value": -5}, "CodeReviewVotedByTfId": {"$value": "cleo-id"}, "CodeReviewVotedByDisplayName": {"$value": "Cleo"}}},
              {"publishedDate": "2026-06-03T10:00:00Z", "properties": null, "identities": null, "comments": [
                {"commentType": "text", "publishedDate": "2026-06-03T10:00:00Z", "author": {"id": "bob-id", "displayName": "Bob", "uniqueName": "bob@example.com"}},
                {"commentType": "text", "publishedDate": "2026-06-03T11:00:00Z", "author": {"id": "ada-id", "displayName": "Ada"}}]},
              {"publishedDate": "2026-06-02T12:00:00Z", {{{{system}}}},
               "properties": {"CodeReviewThreadType": {"$value": "IsDraftUpdate"}, "CodeReviewIsDraftNowSet": {"$value": "1"}}},
              {"publishedDate": "2026-06-02T10:00:00Z", {{{{system}}}},
               "properties": {"CodeReviewThreadType": {"$value": "IsDraftUpdate"}, "CodeReviewIsDraftNowSet": {"$value": "0"}}},
              {"publishedDate": "2026-06-01T10:00:00Z", {{{{system}}}},
               "properties": {"CodeReviewThreadType": {"$value": "RefUpdate"}, "CodeReviewRefNewCommitsCount": {"$value": 1}}}
            ]}
            """);

        var activity = await _provider.ReadActivityAsync(Remote, 9, default);

        Assert.Equal(Utc(2, 10), activity.ReadyAt);
        Assert.Equal(
            [
                new ProviderReview(Bob, ReviewKind.Comment, Utc(3, 10)),
                new ProviderReview(new ProviderUser("ada-id", "Ada", false), ReviewKind.Comment, Utc(3, 11)),
                new ProviderReview(new ProviderUser("cleo-id", "Cleo", false), ReviewKind.ChangesRequested, Utc(4, 10)),
                new ProviderReview(Bob, ReviewKind.Approval, Utc(5, 10)),
            ],
            activity.Reviews);
    }

    [Theory]
    [InlineData(HttpStatusCode.Redirect, "did not accept")]
    [InlineData(HttpStatusCode.NonAuthoritativeInformation, "did not accept")]
    [InlineData(HttpStatusCode.NotFound, "Code (Read)")]
    [InlineData(HttpStatusCode.TooManyRequests, "request limit")]
    public async Task Explains_failures(HttpStatusCode status, string expected)
    {
        _handler.Respond("<html>Sign in</html>", status);

        var exception = await Assert.ThrowsAsync<ProviderException>(
            () => _provider.ListUpdatedAsync(Remote, Utc(1, 0), default));

        Assert.Contains(expected, exception.Message);
    }

    public void Dispose() => _httpClient.Dispose();

    private static DateTime Utc(int day, int hour) => new(2026, 6, day, hour, 0, 0, DateTimeKind.Utc);
}
