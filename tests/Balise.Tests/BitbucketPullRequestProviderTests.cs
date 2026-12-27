using System.Net;
using System.Text;
using Balise.Core.Entities;
using Balise.Core.Git;
using Balise.Core.Providers;

namespace Balise.Tests;

public sealed class BitbucketPullRequestProviderTests : IDisposable
{
    private static readonly GitRemote Remote = new("https://bitbucket.org/team/web.git", "x-token-auth", "secret");

    private readonly StubHandler _handler = new();
    private readonly HttpClient _httpClient;
    private readonly BitbucketPullRequestProvider _provider;

    public BitbucketPullRequestProviderTests()
    {
        _httpClient = new HttpClient(_handler);
        _provider = new BitbucketPullRequestProvider(_httpClient);
    }

    [Theory]
    [InlineData("https://bitbucket.org/team/web.git", true)]
    [InlineData("https://bitbucket.org/team/web", true)]
    [InlineData("https://bitbucket.org/team", false)]
    [InlineData("https://bitbucket.org/scm/team/web.git", false)]
    [InlineData("https://bitbucket.org.example.com/team/web.git", false)]
    [InlineData("https://github.com/team/web.git", false)]
    [InlineData("/tmp/remote", false)]
    public void Supports_only_repositories_on_bitbucket_cloud(string url, bool expected) =>
        Assert.Equal(expected, _provider.Supports(url));

    [Fact]
    public async Task Lists_pull_requests_by_update_time()
    {
        _handler.Respond("""
            {"values": [
              {"id": 7, "title": "Add search", "state": "MERGED",
               "author": {"type": "user", "uuid": "{ada}", "display_name": "Ada"},
               "created_on": "2026-06-01T10:00:00.123456+00:00", "updated_on": "2026-06-02T12:00:05.5+02:00",
               "merge_commit": {"date": "2026-06-02T10:00:00+00:00"}},
              {"id": 8, "title": "Update", "state": "SUPERSEDED", "author": null,
               "created_on": "2026-06-01T10:00:00+00:00", "updated_on": "2026-06-03T10:00:00+00:00",
               "merge_commit": null}
            ]}
            """);

        var result = await _provider.ListUpdatedAsync(
            Remote, new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc).AddMicroseconds(123456), default);

        Assert.Equal(
            [
                new ProviderPullRequest(
                    7, "Add search", "https://bitbucket.org/team/web/pull-requests/7", PullRequestState.Merged,
                    new ProviderUser("{ada}", "Ada", false), Utc(1, 10).AddMicroseconds(123456),
                    Utc(2, 10).AddSeconds(5.5), Utc(2, 10)),
                new ProviderPullRequest(
                    8, "Update", "https://bitbucket.org/team/web/pull-requests/8", PullRequestState.Declined,
                    null, Utc(1, 10), Utc(3, 10), null),
            ],
            result);
        var (uri, authorization) = Assert.Single(_handler.Requests);
        Assert.StartsWith("https://api.bitbucket.org/2.0/repositories/team/web/pullrequests?q=", uri.AbsoluteUri);
        Assert.Contains("updated_on >= 2026-06-01T00:00:00.123456+00:00", Uri.UnescapeDataString(uri.Query));
        Assert.Contains("%2B00%3A00", uri.AbsoluteUri);
        Assert.Equal("Bearer secret", authorization);
    }

    [Fact]
    public async Task Reads_commits_from_all_pages()
    {
        _handler.Respond("""
            {"values": [{"hash": "b", "date": "2026-06-02T10:00:00+00:00",
                         "author": {"raw": "Ada Lovelace <ADA@example.com>", "user": {"type": "user", "uuid": "{ada}", "nickname": "ada"}}}],
             "next": "https://api.bitbucket.org/2.0/next"}
            """);
        _handler.Respond("""
            {"values": [{"hash": "a", "date": "2026-06-01T10:00:00+00:00", "author": {"raw": "no address"}}]}
            """);

        var commits = await _provider.ListCommitsAsync(Remote, 7, default);

        Assert.Equal(
            [
                new ProviderCommit("b", Utc(2, 10), "ada@example.com", new ProviderUser("{ada}", "ada", false)),
                new ProviderCommit("a", Utc(1, 10), null, null),
            ],
            commits);
    }

    [Fact]
    public async Task Reads_reviews_and_state_changes_from_the_activity()
    {
        _handler.Respond("""
            {"values": [
              {"update": {"state": "MERGED", "draft": false, "date": "2026-06-05T10:00:00+00:00"}},
              {"approval": {"date": "2026-06-04T10:00:00+00:00", "user": {"type": "user", "uuid": "{bob}", "display_name": "Bob"}}},
              {"changes_requested": {"date": "2026-06-03T12:00:00+00:00", "user": {"type": "user", "uuid": "{bob}", "display_name": "Bob"}}},
              {"comment": {"created_on": "2026-06-03T11:00:00+00:00", "user": {"type": "app_user", "uuid": "{app}", "display_name": "App"}}},
              {"comment": {"created_on": "2026-06-03T11:00:00+00:00", "pending": true, "user": {"type": "user", "uuid": "{bob}", "display_name": "Bob"}}},
              {"comment": {"created_on": "2026-06-03T11:00:00+00:00", "user": null}},
              {"update": {"state": "OPEN", "draft": false, "date": "2026-06-03T10:00:00+00:00"}},
              {"update": {"state": "OPEN", "draft": false, "date": "2026-06-02T10:00:00+00:00"}},
              {"update": {"state": "OPEN", "draft": true, "date": "2026-06-01T10:00:00+00:00"}}
            ]}
            """);

        var activity = await _provider.ReadActivityAsync(Remote, 7, default);

        var bob = new ProviderUser("{bob}", "Bob", false);
        Assert.Equal(Utc(2, 10), activity.ReadyAt);
        Assert.Equal(Utc(5, 10), activity.MergedAt);
        Assert.Equal(
            [
                new ProviderReview(new ProviderUser("{app}", "App", true), ReviewKind.Comment, Utc(3, 11)),
                new ProviderReview(bob, ReviewKind.ChangesRequested, Utc(3, 12)),
                new ProviderReview(bob, ReviewKind.Approval, Utc(4, 10)),
            ],
            activity.Reviews);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "request limit")]
    [InlineData(HttpStatusCode.Unauthorized, "did not accept")]
    [InlineData(HttpStatusCode.Forbidden, "read:pullrequest:bitbucket")]
    [InlineData(HttpStatusCode.BadGateway, "502")]
    [InlineData(HttpStatusCode.Redirect, "302")]
    [InlineData(HttpStatusCode.OK, "unexpected response")]
    public async Task Explains_failures_without_revealing_the_token(HttpStatusCode status, string expected)
    {
        _handler.Respond("not json", status);

        var exception = await Assert.ThrowsAsync<ProviderException>(
            () => _provider.ListUpdatedAsync(Remote, Utc(1, 0), default));

        Assert.Contains(expected, exception.Message);
        Assert.DoesNotContain("secret", exception.ToString());
    }

    [Theory]
    [InlineData("https://example.com/next")]
    [InlineData("http://api.bitbucket.org/2.0/next")]
    public async Task Does_not_send_the_token_to_another_address(string next)
    {
        _handler.Respond($$"""{"values": [], "next": "{{next}}"}""");

        await Assert.ThrowsAsync<ProviderException>(() => _provider.ListCommitsAsync(Remote, 7, default));
        Assert.Single(_handler.Requests);
    }

    public void Dispose() => _httpClient.Dispose();

    private static DateTime Utc(int day, int hour) => new(2026, 6, day, hour, 0, 0, DateTimeKind.Utc);

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Content)> _responses = new();

        public List<(Uri Uri, string? Authorization)> Requests { get; } = [];

        public void Respond(string content, HttpStatusCode status = HttpStatusCode.OK) =>
            _responses.Enqueue((status, content));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!, request.Headers.Authorization?.ToString()));
            var (status, content) = _responses.Dequeue();
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(content, Encoding.UTF8, "application/json"),
            });
        }
    }
}
