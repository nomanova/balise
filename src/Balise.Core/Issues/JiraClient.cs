using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Balise.Core.Providers;

namespace Balise.Core.Issues;

/// <summary>Reads issues through the REST API of Jira Cloud.</summary>
/// <param name="httpClient">Must not follow redirects.</param>
public sealed class JiraClient(HttpClient httpClient) : IJiraClient
{
    // Tokens with scopes are only accepted here, and not at the address of the site itself.
    private const string Host = "api.atlassian.com";
    private const string Scope = "read:jira-work";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JiraDateConverter() },
    };

    private readonly ProviderApi _api = new(httpClient, "Jira", Host, "issues", Scope, JsonOptions);

    // Larger requests are only accepted under conditions that depend on the site.
    public int MaxIssues => 100;

    public async Task<string> FindCloudIdAsync(string siteUrl, CancellationToken cancellationToken)
    {
        var uri = new Uri(new Uri(siteUrl), "/_edge/tenant_info");
        var site = new ProviderApi(httpClient, "Jira", uri.Host, "issues", Scope, JsonOptions);
        try
        {
            var (tenant, _) = await site.GetAsync<TenantJson>(uri, null, cancellationToken);
            return Guid.TryParse(tenant.CloudId, out var id)
                ? id.ToString()
                : throw new ProviderException("Jira returned an unexpected response.");
        }
        catch (ProviderException exception)
        {
            throw new ProviderException($"No Jira site was found at {uri.Host}.", exception);
        }
    }

    public Task CheckAccessAsync(JiraSite site, CancellationToken cancellationToken) =>
        _api.GetAsync<JsonElement>(CreateUri(site, "status"), Authorize(site), cancellationToken);

    public async Task<IReadOnlyList<JiraIssue>> ReadIssuesAsync(
        JiraSite site, IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        var body = new { issueIdsOrKeys = keys, fields = new[] { "issuetype", "status", "created", "updated" } };
        var result = await PostAsync<IssuesJson>(site, "issue/bulkfetch", body, cancellationToken);
        return result.Issues
            .Select(i => new JiraIssue(
                i.Id,
                i.Key.ToUpperInvariant(),
                i.Fields.IssueType?.Name ?? "",
                i.Fields.Status?.Name ?? "",
                i.Fields.Created.UtcDateTime,
                i.Fields.Updated.UtcDateTime))
            .ToList();
    }

    public async Task<IReadOnlyList<JiraStatusChange>> ReadStatusChangesAsync(
        JiraSite site, IReadOnlyCollection<string> issueIds, CancellationToken cancellationToken)
    {
        var changes = new List<JiraStatusChange>();
        string? nextPageToken = null;
        do
        {
            var body = new { issueIdsOrKeys = issueIds, fieldIds = new[] { "status" }, maxResults = 1000, nextPageToken };
            var page = await PostAsync<ChangelogsJson>(site, "changelog/bulkfetch", body, cancellationToken);
            changes.AddRange(
                from issue in page.IssueChangeLogs ?? []
                from history in issue.ChangeHistories ?? []
                from item in history.Items ?? []
                where item.FieldId == "status"
                select new JiraStatusChange(
                    issue.IssueId, item.From ?? "", item.To ?? "", history.Created.UtcDateTime));
            nextPageToken = page.NextPageToken;
        }
        while (!string.IsNullOrEmpty(nextPageToken));

        return changes.OrderBy(c => c.ChangedAt).ToList();
    }

    private async Task<T> PostAsync<T>(JiraSite site, string path, object body, CancellationToken cancellationToken) =>
        (await _api.PostAsync<T>(CreateUri(site, path), Authorize(site), body, cancellationToken)).Content;

    private static Uri CreateUri(JiraSite site, string path) =>
        new($"https://{Host}/ex/jira/{Uri.EscapeDataString(site.CloudId)}/rest/api/3/{path}");

    private static AuthenticationHeaderValue Authorize(JiraSite site) =>
        new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{site.Email}:{site.Token}")));

    private sealed record TenantJson(string? CloudId);

    private sealed record IssuesJson(List<IssueJson> Issues);

    private sealed record IssueJson(string Id, string Key, FieldsJson Fields);

    private sealed record FieldsJson(NameJson? IssueType, NameJson? Status, DateTimeOffset Created, DateTimeOffset Updated);

    private sealed record NameJson(string? Name);

    private sealed record ChangelogsJson(List<IssueChangelogJson>? IssueChangeLogs, string? NextPageToken);

    private sealed record IssueChangelogJson(string IssueId, List<HistoryJson>? ChangeHistories);

    private sealed record HistoryJson(DateTimeOffset Created, List<ChangeJson>? Items);

    private sealed record ChangeJson(
        string? FieldId,
        [property: JsonPropertyName("fromString")] string? From,
        [property: JsonPropertyName("toString")] string? To);

    /// <summary>
    /// Reads dates such as "2026-06-01T10:00:00.000+0200", without a colon in the offset. The documentation of the
    /// bulk changelog also shows Unix times.
    /// </summary>
    private sealed class JiraDateConverter : JsonConverter<DateTimeOffset>
    {
        private const long FirstMilliseconds = 100_000_000_000;

        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var time))
            {
                return time < FirstMilliseconds
                    ? DateTimeOffset.FromUnixTimeSeconds(time)
                    : DateTimeOffset.FromUnixTimeMilliseconds(time);
            }

            return reader.TokenType == JsonTokenType.String && DateTimeOffset.TryParse(
                reader.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
                ? date
                : throw new JsonException("Expected a date.");
        }

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value);
    }
}
