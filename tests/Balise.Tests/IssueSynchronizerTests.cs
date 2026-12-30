using Balise.Core.Entities;
using Balise.Core.Issues;
using Balise.Core.Providers;
using Balise.Data.Issues;
using Balise.Data.Sync;
using Balise.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Balise.Tests;

public sealed class IssueSynchronizerTests : IDisposable
{
    private const string Url = "https://example.atlassian.net";
    private static readonly DateTime Start = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    private readonly TemporaryDirectory _directory = new();
    private readonly FakeJiraClient _client = new();
    private readonly TestDatabase _database;
    private readonly JiraService _service;
    private readonly IssueSynchronizer _synchronizer;

    public IssueSynchronizerTests()
    {
        _database = new TestDatabase(_directory);
        _service = new JiraService(_database, _database.Writer, _client, _database.TokenProtector);
        _synchronizer = new IssueSynchronizer(_database, _database.Writer, _client, _database.TokenProtector);
    }

    [Fact]
    public async Task Does_nothing_without_a_connection()
    {
        await SyncAsync(await AddRepositoryAsync("web", "WEB-1"));

        Assert.Empty(_client.Requests);
    }

    [Fact]
    public async Task Imports_issues_in_batches_and_later_only_what_changed()
    {
        await ConnectAsync();
        var id = await AddRepositoryAsync("web", "WEB-1 a", "WEB-2 b", "UTF-8 c", "WEB-1 d", "none");
        AddIssue("1", "WEB-1", "Done", (1, "Backlog", "In Progress"), (2, "In Progress", "Done"));
        AddIssue("2", "WEB-2", "Backlog");

        await SyncAsync(id);

        var issues = await GetIssuesAsync();
        Assert.Equal([("WEB-1", "Backlog", 2), ("WEB-2", "Backlog", 0)],
            issues.Select(i => (i.Key, i.InitialStatus, i.StatusChanges.Count)));
        Assert.Equal(["Backlog", "Done", "In Progress"], await _service.ListStatusesAsync());
        Assert.NotNull((await _service.FindAsync())!.LastSyncedAt);

        _client.Requests.Clear();
        _client.Issues[1] = _client.Issues[1] with { Status = "In Progress", UpdatedAt = Start.AddDays(9) };
        _client.Changes.Add(new("2", "Backlog", "In Progress", Start.AddDays(9)));
        await SyncAsync(id);

        Assert.Equal(["changes 2"], _client.Requests.Where(r => r.StartsWith("changes")));
        Assert.Equal("In Progress", Assert.Single((await GetIssuesAsync())[1].StatusChanges).ToStatus);
    }

    [Fact]
    public async Task Failure_keeps_what_was_imported_and_is_cleared_by_the_next_success()
    {
        await ConnectAsync();
        var id = await AddRepositoryAsync("web", "WEB-1", "WEB-2", "WEB-3");
        AddIssue("1", "WEB-1", "Done");
        AddIssue("3", "WEB-3", "Done");
        _client.OnRead = () =>
        {
            if (_client.Requests.Count > 1)
            {
                throw new ProviderException("Limit reached.");
            }
        };

        await Assert.ThrowsAsync<ProviderException>(() => SyncAsync(id));
        Assert.Single(await GetIssuesAsync());
        Assert.Equal("Limit reached.", (await _service.FindAsync())!.LastError);

        _client.OnRead = () => { };
        await SyncAsync(id);
        Assert.Equal(2, (await GetIssuesAsync()).Count);
        Assert.Null((await _service.FindAsync())!.LastError);
    }

    [Fact]
    public async Task Stores_nothing_when_disconnected_during_the_import()
    {
        await ConnectAsync();
        var id = await AddRepositoryAsync("web", "WEB-1");
        AddIssue("1", "WEB-1", "Done");
        _client.OnRead = () => _service.DisconnectAsync().GetAwaiter().GetResult();

        await SyncAsync(id);

        Assert.Empty(await GetIssuesAsync());
    }

    [Fact]
    public async Task Removing_a_repository_removes_issues_that_no_other_uses()
    {
        await ConnectAsync();
        var web = await AddRepositoryAsync("web", "WEB-1", "WEB-2");
        await AddRepositoryAsync("api", "WEB-2");
        AddIssue("1", "WEB-1", "Done");
        AddIssue("2", "WEB-2", "Done", (1, "Backlog", "Done"));
        await SyncAsync(web);

        await new RepositorySynchronizer(
            _database, _database.Writer, new FakeGitClient(), _database.TokenProtector,
            Options.Create(_database.BaliseOptions)).DeleteAsync(web, default);

        Assert.Equal(["WEB-2"], (await GetIssuesAsync()).Select(i => i.Key));
    }

    [Theory]
    [InlineData("example.atlassian.net")]
    [InlineData(" https://Example.atlassian.net/browse/WEB-1 ")]
    public async Task Stores_the_site_address_and_an_encrypted_token(string url)
    {
        await _service.SaveAsync(url, " ada@example.com ", " secret ", ["In Progress", "in progress"]);

        var connection = (await _service.FindAsync())!;
        Assert.Equal((Url, "ada@example.com"), (connection.Url, connection.Email));
        Assert.Equal(["In Progress"], connection.StartStatuses);
        Assert.DoesNotContain("secret", connection.ProtectedToken);
        Assert.Equal(new JiraSite($"id of {Url}", "ada@example.com", "secret"), _client.CheckedSite);
    }

    [Theory]
    [InlineData("http://example.atlassian.net")]
    [InlineData("https://example.com")]
    [InlineData("https://example.atlassian.net.example.com")]
    [InlineData("https://localhost:8080")]
    [InlineData("")]
    public async Task Rejects_other_addresses(string url)
    {
        await Assert.ThrowsAsync<InvalidJiraConnectionException>(
            () => _service.SaveAsync(url, "ada@example.com", "secret", ["In Progress"]));
        Assert.Null(_client.CheckedSite);
    }

    [Fact]
    public async Task Changing_the_connection_keeps_the_token_and_issues_only_for_the_same_site()
    {
        await ConnectAsync();
        AddIssue("1", "WEB-1", "Done");
        await SyncAsync(await AddRepositoryAsync("web", "WEB-1"));

        await _service.SaveAsync(Url, "bob@example.com", null, ["Doing"]);
        Assert.Equal("secret", _client.CheckedSite!.Token);
        Assert.Single(await GetIssuesAsync());

        await Assert.ThrowsAsync<InvalidJiraConnectionException>(
            () => _service.SaveAsync("other.atlassian.net", "bob@example.com", null, ["Doing"]));
        await _service.SaveAsync("other.atlassian.net", "bob@example.com", "other", ["Doing"]);
        Assert.Empty(await GetIssuesAsync());
        Assert.Equal("https://other.atlassian.net", (await _service.FindAsync())!.Url);
    }

    [Fact]
    public async Task Does_not_store_a_connection_that_jira_rejects()
    {
        _client.OnCheck = () => throw new ProviderException("Not accepted.");

        await Assert.ThrowsAsync<ProviderException>(ConnectAsync);

        Assert.Null(await _service.FindAsync());
    }

    public void Dispose() => _directory.Dispose();

    private Task ConnectAsync() => _service.SaveAsync(Url, "ada@example.com", "secret", ["In Progress"]);

    private Task SyncAsync(int repositoryId) => _synchronizer.SyncAsync(repositoryId, null, default);

    private void AddIssue(string id, string key, string status, params (int Day, string From, string To)[] changes)
    {
        _client.Issues.Add(new(id, key, "Story", status, Start, Start.AddDays(5)));
        _client.Changes.AddRange(changes.Select(c => new JiraStatusChange(id, c.From, c.To, Start.AddDays(c.Day))));
    }

    private async Task<int> AddRepositoryAsync(string name, params string[] titles)
    {
        var id = await _database.AddRepositoryAsync($"https://example.com/{name}");
        await using var context = _database.CreateDbContext();
        context.PullRequests.AddRange(titles.Select((title, index) => new PullRequest
        {
            RepositoryId = id, Number = index + 1, Title = title, Url = "https://example.com",
        }));
        await context.SaveChangesAsync();
        return id;
    }

    private async Task<List<Issue>> GetIssuesAsync()
    {
        await using var context = _database.CreateDbContext();
        return await context.Issues.AsNoTracking().Include(i => i.StatusChanges).OrderBy(i => i.Key).ToListAsync();
    }
}
