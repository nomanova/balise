using Balise.Core;
using Balise.Core.Entities;
using Balise.Core.Issues;
using Balise.Core.Providers;
using Microsoft.EntityFrameworkCore;

namespace Balise.Data.Issues;

/// <summary>The input is invalid; the message can be shown to the user.</summary>
public class InvalidJiraConnectionException(string message) : Exception(message);

/// <summary>Manages the connection to Jira.</summary>
public sealed class JiraService(
    IDbContextFactory<BaliseDbContext> contextFactory,
    DatabaseWriter writer,
    IJiraClient client,
    ITokenProtector tokenProtector)
{
    private const string HostSuffix = ".atlassian.net";

    public async Task<JiraConnection?> FindAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.JiraConnections.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<int> CountIssuesAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.Issues.CountAsync(cancellationToken);
    }

    /// <summary>Lists the names of all statuses that the imported issues have or had.</summary>
    public async Task<List<string>> ListStatusesAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var initial = await context.Issues.Select(i => i.InitialStatus).Distinct().ToListAsync(cancellationToken);
        var later = await context.IssueStatusChanges.Select(c => c.ToStatus).Distinct().ToListAsync(cancellationToken);
        return initial.Concat(later)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Creates or changes the connection, after checking that Jira accepts it.</summary>
    /// <param name="newToken">Replaces the stored token. When empty, the stored token is kept.</param>
    /// <param name="startStatuses">Applies immediately, without another import.</param>
    /// <exception cref="ProviderException">Jira did not accept the connection.</exception>
    public async Task SaveAsync(
        string? url, string? email, string? newToken, IEnumerable<string> startStatuses,
        CancellationToken cancellationToken = default)
    {
        var siteUrl = NormalizeUrl(url);
        var account = email?.Trim() ?? "";
        if (account.Length is 0 or > 320 || !account.Contains('@'))
        {
            throw new InvalidJiraConnectionException("Enter the email address of the account that the token belongs to.");
        }

        var statuses = startStatuses
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (statuses.Count == 0)
        {
            throw new InvalidJiraConnectionException("Choose at least one status that means that work has started.");
        }

        // The stored token belongs to the stored site.
        var stored = await FindAsync(cancellationToken);
        var protectedToken = !string.IsNullOrWhiteSpace(newToken) ? tokenProtector.Protect(newToken.Trim())
            : stored?.Url == siteUrl ? stored.ProtectedToken
            : throw new InvalidJiraConnectionException("Enter an API token.");
        var cloudId = stored?.Url == siteUrl ? stored.CloudId : await client.FindCloudIdAsync(siteUrl, cancellationToken);
        await client.CheckAccessAsync(
            new JiraSite(cloudId, account, tokenProtector.Unprotect(protectedToken)), cancellationToken);

        await writer.WriteAsync(async context =>
        {
            var connection = await context.JiraConnections.FirstOrDefaultAsync(cancellationToken);
            if (connection is not null && connection.CloudId != cloudId)
            {
                await context.Issues.ExecuteDeleteAsync(cancellationToken);
                context.JiraConnections.Remove(connection);
                connection = null;
            }

            if (connection is null)
            {
                connection = new JiraConnection { Url = siteUrl, CloudId = cloudId, Email = account, ProtectedToken = protectedToken };
                context.JiraConnections.Add(connection);
            }

            connection.Url = siteUrl;
            connection.Email = account;
            connection.ProtectedToken = protectedToken;
            connection.StartStatuses = statuses;
            connection.LastError = null;
            await context.SaveChangesAsync(cancellationToken);
        }, cancellationToken);
    }

    /// <summary>Removes the connection with its token, and all imported issues.</summary>
    public Task DisconnectAsync(CancellationToken cancellationToken = default) =>
        writer.WriteAsync(async context =>
        {
            await context.JiraConnections.ExecuteDeleteAsync(cancellationToken);
            await context.Issues.ExecuteDeleteAsync(cancellationToken);
        }, cancellationToken);

    /// <summary>Accepts any address within the site, and returns the address of the site itself.</summary>
    private static string NormalizeUrl(string? url)
    {
        var text = url?.Trim() ?? "";
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = $"https://{text}";
        }

        // The token is only ever sent to Atlassian, but the address is requested to find the site.
        return Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.IsDefaultPort
            && uri.Host.Length > HostSuffix.Length
            && uri.Host.EndsWith(HostSuffix, StringComparison.OrdinalIgnoreCase)
            ? $"https://{uri.Host.ToLowerInvariant()}"
            : throw new InvalidJiraConnectionException("Enter the address of a Jira Cloud site, such as https://example.atlassian.net.");
    }
}
