using Balise.Core;
using Balise.Core.Entities;
using Balise.Core.Git;
using Balise.Core.Issues;
using Balise.Core.Providers;
using Balise.Data.Sync;
using Microsoft.EntityFrameworkCore;

namespace Balise.Data.Issues;

/// <summary>Imports the Jira issues that the stored pull requests of a repository refer to in their titles.</summary>
public sealed class IssueSynchronizer(
    IDbContextFactory<BaliseDbContext> contextFactory,
    DatabaseWriter writer,
    IJiraClient client,
    ITokenProtector tokenProtector)
{
    /// <summary>Does nothing without a connection to Jira. Stores on the connection whether the import succeeded.</summary>
    /// <exception cref="ProviderException">The import stopped early; the message can be shown to the user.</exception>
    public async Task SyncAsync(
        int repositoryId, Action<SyncProgress>? onProgress, CancellationToken cancellationToken)
    {
        JiraConnection? connection;
        List<string> titles;
        await using (var context = await contextFactory.CreateDbContextAsync(cancellationToken))
        {
            connection = await context.JiraConnections.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
            if (connection is null)
            {
                return;
            }

            titles = await context.PullRequests
                .Where(p => p.RepositoryId == repositoryId)
                .Select(p => p.Title)
                .ToListAsync(cancellationToken);
        }

        try
        {
            var site = new JiraSite(connection.CloudId, connection.Email, tokenProtector.Unprotect(connection.ProtectedToken));
            var keys = titles.SelectMany(IssueKey.Find).Distinct().ToList();
            var processed = 0;
            foreach (var batch in keys.Chunk(client.MaxIssues))
            {
                onProgress?.Invoke(new SyncProgress(processed, keys.Count, SyncStep.Issues));
                await ImportAsync(connection.Id, site, batch, cancellationToken);
                processed += batch.Length;
            }
        }
        catch (Exception exception) when (exception is ProviderException or GitException)
        {
            await SaveResultAsync(connection.Id, exception.Message, cancellationToken);
            throw;
        }

        await SaveResultAsync(connection.Id, null, cancellationToken);
    }

    /// <summary>Removes issues that no pull request refers to any more.</summary>
    internal static async Task RemoveUnusedAsync(BaliseDbContext context, CancellationToken cancellationToken)
    {
        var issues = await context.Issues.Select(i => new { i.Id, i.Key }).ToListAsync(cancellationToken);
        if (issues.Count == 0)
        {
            return;
        }

        var titles = await context.PullRequests.Select(p => p.Title).ToListAsync(cancellationToken);
        var used = titles.SelectMany(IssueKey.Find).ToHashSet();
        foreach (var ids in issues.Where(i => !used.Contains(i.Key)).Select(i => i.Id).Chunk(500))
        {
            await context.Issues.Where(i => ids.Contains(i.Id)).ExecuteDeleteAsync(cancellationToken);
        }
    }

    private async Task ImportAsync(
        int connectionId, JiraSite site, IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        // A key that the title does not mention belongs to an issue that has moved. It could not be found again.
        var issues = (await client.ReadIssuesAsync(site, keys, cancellationToken))
            .Where(i => keys.Contains(i.Key))
            .ToList();
        var ids = issues.Select(i => i.Id).ToList();
        Dictionary<string, DateTime> stored;
        await using (var context = await contextFactory.CreateDbContextAsync(cancellationToken))
        {
            stored = await context.Issues
                .Where(i => ids.Contains(i.ExternalId))
                .ToDictionaryAsync(i => i.ExternalId, i => i.UpdatedAt, cancellationToken);
        }

        var changed = issues
            .Where(i => !stored.TryGetValue(i.Id, out var updatedAt) || updatedAt != i.UpdatedAt)
            .ToList();
        if (changed.Count == 0)
        {
            return;
        }

        var changes = (await client.ReadStatusChangesAsync(site, changed.Select(i => i.Id).ToList(), cancellationToken))
            .ToLookup(c => c.IssueId);
        await writer.WriteAsync(
            context => SaveAsync(context, connectionId, changed, changes, cancellationToken), cancellationToken);
    }

    private static async Task SaveAsync(
        BaliseDbContext context,
        int connectionId,
        List<JiraIssue> issues,
        ILookup<string, JiraStatusChange> changes,
        CancellationToken cancellationToken)
    {
        // The connection can be removed or replaced in the meantime.
        if (!await context.JiraConnections.AnyAsync(c => c.Id == connectionId, cancellationToken))
        {
            return;
        }

        // Replacing them also covers an import of the same issue for another repository.
        var ids = issues.Select(i => i.Id).ToList();
        var keys = issues.Select(i => i.Key).ToList();
        await context.Issues
            .Where(i => ids.Contains(i.ExternalId) || keys.Contains(i.Key))
            .ExecuteDeleteAsync(cancellationToken);
        context.Issues.AddRange(issues.Select(issue => new Issue
        {
            ExternalId = issue.Id,
            Key = issue.Key,
            Type = issue.Type,
            Status = issue.Status,
            InitialStatus = changes[issue.Id].FirstOrDefault()?.From ?? issue.Status,
            CreatedAt = issue.CreatedAt,
            UpdatedAt = issue.UpdatedAt,
            StatusChanges = changes[issue.Id]
                .Select(c => new IssueStatusChange { FromStatus = c.From, ToStatus = c.To, ChangedAt = c.ChangedAt })
                .ToList(),
        }));
        await context.SaveChangesAsync(cancellationToken);
    }

    private Task SaveResultAsync(int connectionId, string? error, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return writer.WriteAsync(context => context.JiraConnections
            .Where(c => c.Id == connectionId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.LastSyncedAt, c => error == null ? now : c.LastSyncedAt)
                .SetProperty(c => c.LastError, error), cancellationToken), cancellationToken);
    }
}
