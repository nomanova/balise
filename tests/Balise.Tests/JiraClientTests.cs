using System.Net;
using Balise.Core.Issues;
using Balise.Core.Providers;
using Balise.Tests.Support;

namespace Balise.Tests;

public sealed class JiraClientTests : IDisposable
{
    private const string CloudId = "11111111-2222-3333-4444-555555555555";
    private const string Root = $"https://api.atlassian.com/ex/jira/{CloudId}/rest/api/3/";
    private static readonly JiraSite Site = new(CloudId, "ada@example.com", "secret");

    private readonly StubHttpHandler _handler = new();
    private readonly HttpClient _httpClient;
    private readonly JiraClient _client;

    public JiraClientTests()
    {
        _httpClient = new HttpClient(_handler);
        _client = new JiraClient(_httpClient);
    }

    [Fact]
    public async Task Finds_the_site_without_sending_credentials()
    {
        _handler.Respond($$"""{"cloudId": "{{CloudId}}"}""");

        Assert.Equal(CloudId, await _client.FindCloudIdAsync("https://example.atlassian.net", default));

        Assert.Equal([(new Uri("https://example.atlassian.net/_edge/tenant_info"), (string?)null)], _handler.Requests);
    }

    [Fact]
    public async Task Explains_that_a_site_does_not_exist()
    {
        _handler.Respond("", HttpStatusCode.NotFound);

        var exception = await Assert.ThrowsAsync<ProviderException>(
            () => _client.FindCloudIdAsync("https://example.atlassian.net", default));

        Assert.Equal("No Jira site was found at example.atlassian.net.", exception.Message);
    }

    [Fact]
    public async Task Reads_issues()
    {
        _handler.Respond("""
            {"issueErrors": [], "issues": [{"id": "100", "key": "WEB-1", "fields": {
              "issuetype": {"name": "Story"}, "status": {"name": "Done"},
              "created": "2026-06-01T10:00:00.000+0200", "updated": "2026-06-02T10:00:00.123+0000"}}]}
            """);

        var issues = await _client.ReadIssuesAsync(Site, ["WEB-1", "WEB-2"], default);

        Assert.Equal([new JiraIssue("100", "WEB-1", "Story", "Done", Utc(1, 8), Utc(2, 10).AddMilliseconds(123))], issues);
        Assert.Equal([(new Uri(Root + "issue/bulkfetch"), "Basic YWRhQGV4YW1wbGUuY29tOnNlY3JldA==")], _handler.Requests);
        Assert.Contains("""
            "issueIdsOrKeys":["WEB-1","WEB-2"]
            """.Trim(), _handler.Bodies[0]);
    }

    [Fact]
    public async Task Reads_status_changes_from_all_pages_with_the_oldest_first()
    {
        // The documentation describes the date as text, but shows a number.
        _handler.Respond("""
            {"nextPageToken": "next", "issueChangeLogs": [{"issueId": "100", "changeHistories": [
              {"id": "2", "created": 1780480800, "items": [{"field": "status", "fieldId": "status", "fromString": "In Progress", "toString": "Done"}]}]}]}
            """);
        _handler.Respond("""
            {"issueChangeLogs": [{"issueId": "100", "changeHistories": [
              {"id": "1", "created": "2026-06-02T10:00:00.000+0000", "items": [
                {"field": "assignee", "fieldId": "assignee", "fromString": null, "toString": "Ada"},
                {"field": "status", "fieldId": "status", "fromString": "Backlog", "toString": "In Progress"}]}]}]}
            """);

        var changes = await _client.ReadStatusChangesAsync(Site, ["100"], default);

        Assert.Equal(
            [
                new JiraStatusChange("100", "Backlog", "In Progress", Utc(2, 10)),
                new JiraStatusChange("100", "In Progress", "Done", Utc(3, 10)),
            ],
            changes);
        Assert.Contains("\"nextPageToken\":\"next\"", _handler.Bodies[1]);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "did not accept")]
    [InlineData(HttpStatusCode.Forbidden, "read:jira-work")]
    [InlineData(HttpStatusCode.TooManyRequests, "request limit")]
    public async Task Explains_failures(HttpStatusCode status, string expected)
    {
        _handler.Respond("", status);

        var exception = await Assert.ThrowsAsync<ProviderException>(() => _client.CheckAccessAsync(Site, default));

        Assert.Contains(expected, exception.Message);
    }

    [Fact]
    public void Does_not_reveal_the_token_as_text() => Assert.DoesNotContain("secret", Site.ToString());

    public void Dispose() => _httpClient.Dispose();

    private static DateTime Utc(int day, int hour) => new(2026, 6, day, hour, 0, 0, DateTimeKind.Utc);
}
