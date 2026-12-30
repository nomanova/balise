using System.Security.Cryptography;
using System.Text;
using Balise.Core;
using Balise.Core.Entities;
using Balise.Core.Git;
using Balise.Data.Issues;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Balise.Data.Sync;

public enum SyncStep
{
    Commits,
    PullRequests,
    Issues,
}

/// <param name="Analysed">The number of commits, pull requests or issues processed so far.</param>
/// <param name="Total">The number to process in this sync. Not known for pull requests.</param>
public sealed record SyncProgress(int Analysed, int Total, SyncStep Step = SyncStep.Commits);

/// <summary>Brings the stored commits of a repository in line with its remote default branch.</summary>
public sealed class RepositorySynchronizer(
    IDbContextFactory<BaliseDbContext> contextFactory,
    DatabaseWriter writer,
    IGitClient gitClient,
    ITokenProtector tokenProtector,
    IOptions<BaliseOptions> options)
{
    // Increase when a change to the analysis requires all commits to be analysed again.
    private const int AnalysisVersion = 1;
    private const int BatchSize = 500;

    public async Task SyncAsync(
        int repositoryId, Action<SyncProgress>? onProgress, CancellationToken cancellationToken)
    {
        TrackedRepository repository;
        await using (var context = await contextFactory.CreateDbContextAsync(cancellationToken))
        {
            repository = await context.Repositories.AsNoTracking()
                .FirstAsync(r => r.Id == repositoryId, cancellationToken);
        }

        var clonePath = options.Value.GetClonePath(repositoryId);
        var token = repository.ProtectedToken is null ? null : tokenProtector.Unprotect(repository.ProtectedToken);
        var remote = new GitRemote(repository.Url, repository.Username, token);

        var head = await gitClient.FetchAsync(remote, clonePath, cancellationToken);
        IReadOnlyList<string> reachable = head is null
            ? []
            : await gitClient.ListCommitsAsync(clonePath, head.Sha, cancellationToken);
        var mailmapText = head is null
            ? null
            : await gitClient.ReadFileAsync(clonePath, head.Sha, ".mailmap", cancellationToken);

        var patterns = options.Value.ExcludedFilePatterns;
        var fingerprint = CreateFingerprint(mailmapText, patterns);
        var stored = await LoadStoredShasAsync(repositoryId, cancellationToken);
        var reanalyse = stored.Count > 0 && repository.AnalysisFingerprint != fingerprint;
        if (stored.Count == 0)
        {
            // Lets an interrupted first sync continue where it stopped.
            await UpdateRepositoryAsync(repositoryId, head?.Branch, fingerprint, cancellationToken);
        }

        var pending = reanalyse ? reachable : reachable.Where(sha => !stored.Contains(sha)).ToList();
        var import = new Import(repositoryId, Mailmap.Parse(mailmapText));
        var filter = new LineCountFilter(patterns);
        var analysed = 0;
        onProgress?.Invoke(new SyncProgress(0, pending.Count));
        foreach (var batch in pending.Chunk(BatchSize))
        {
            var commits = await gitClient.ReadCommitsAsync(clonePath, batch, filter, cancellationToken);
            await SaveBatchAsync(import, commits, replaceExisting: reanalyse, cancellationToken);
            analysed += batch.Length;
            onProgress?.Invoke(new SyncProgress(analysed, pending.Count));
        }

        stored.ExceptWith(reachable);
        await RemoveCommitsAsync(repositoryId, stored, cancellationToken);
        await UpdateRepositoryAsync(repositoryId, head?.Branch, fingerprint, cancellationToken);
    }

    /// <summary>Deletes the repository, its commits, its clone, and contributors and issues that are no longer used.</summary>
    public async Task DeleteAsync(int repositoryId, CancellationToken cancellationToken)
    {
        await writer.WriteAsync(async context =>
        {
            await context.Repositories.Where(r => r.Id == repositoryId).ExecuteDeleteAsync(cancellationToken);

            // Bots stay, so that they are still left out when another repository uses them later.
            await context.ProviderAccounts
                .Where(a => !a.IsBot
                    && !context.PullRequests.Any(p => p.AuthorId == a.Id)
                    && !context.PullRequestReviews.Any(r => r.ReviewerId == a.Id))
                .ExecuteDeleteAsync(cancellationToken);
            await RemoveUnusedContributorsAsync(context, cancellationToken);
            await IssueSynchronizer.RemoveUnusedAsync(context, cancellationToken);
        }, cancellationToken);
        CloneDirectory.Delete(options.Value.GetClonePath(repositoryId));
    }

    private async Task<HashSet<string>> LoadStoredShasAsync(int repositoryId, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.Commits
            .Where(c => c.RepositoryId == repositoryId)
            .Select(c => c.Sha)
            .ToHashSetAsync(cancellationToken);
    }

    private Task SaveBatchAsync(
        Import import, IReadOnlyList<GitCommit> commits, bool replaceExisting, CancellationToken cancellationToken) =>
        writer.WriteAsync(async context =>
        {
            if (replaceExisting)
            {
                var shas = commits.Select(c => c.Sha).ToList();
                await context.Commits
                    .Where(c => c.RepositoryId == import.RepositoryId && shas.Contains(c.Sha))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            var authored = commits.Select(c => (Commit: c, Author: ResolveAuthor(import.Mailmap, c))).ToList();
            var emails = authored.Select(a => a.Author.Email).Distinct().ToList();
            var contributors = await context.Contributors
                .Where(c => emails.Contains(c.Email))
                .ToDictionaryAsync(c => c.Email, cancellationToken);

            foreach (var (commit, author) in authored)
            {
                if (!contributors.TryGetValue(author.Email, out var contributor))
                {
                    contributor = new Contributor { Name = author.Name, Email = author.Email };
                    contributors.Add(author.Email, contributor);
                    context.Contributors.Add(contributor);
                }

                // Commits arrive newest first, so the first one holds the most recent name.
                if (import.NamedEmails.Add(author.Email))
                {
                    contributor.Name = author.Name;
                }

                context.Commits.Add(new Commit
                {
                    RepositoryId = import.RepositoryId,
                    Contributor = contributor,
                    Sha = commit.Sha,
                    AuthoredAt = commit.AuthoredAt.UtcDateTime,
                    AuthorDate = DateOnly.FromDateTime(commit.AuthoredAt.DateTime),
                    LinesAdded = commit.LinesAdded,
                    LinesRemoved = commit.LinesRemoved,
                    FilesChanged = commit.FilesChanged,
                    IsMerge = commit.IsMerge,
                });
            }

            await context.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

    private Task RemoveCommitsAsync(
        int repositoryId, IReadOnlyCollection<string> shas, CancellationToken cancellationToken) =>
        writer.WriteAsync(async context =>
        {
            foreach (var batch in shas.Chunk(BatchSize))
            {
                await context.Commits
                    .Where(c => c.RepositoryId == repositoryId && batch.Contains(c.Sha))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            await RemoveUnusedContributorsAsync(context, cancellationToken);
        }, cancellationToken);

    private Task UpdateRepositoryAsync(
        int repositoryId, string? branch, string fingerprint, CancellationToken cancellationToken) =>
        writer.WriteAsync(context => context.Repositories
            .Where(r => r.Id == repositoryId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(r => r.DefaultBranch, branch)
                .SetProperty(r => r.AnalysisFingerprint, fingerprint), cancellationToken), cancellationToken);

    /// <summary>
    /// Removes contributors without commits. Linked identities stay as long as one of them has commits, so that
    /// a link survives when the commits of one identity disappear. Excluded contributors and their linked identities
    /// always stay, so that they are still excluded when their commits come back.
    /// </summary>
    private static async Task RemoveUnusedContributorsAsync(BaliseDbContext context, CancellationToken cancellationToken)
    {
        var unused = context.Contributors
            .Where(contributor => !context.Commits.Any(c => c.ContributorId == contributor.Id));

        // Linked identities refer to their primary, so they have to go first.
        await unused
            .Where(contributor => contributor.PrimaryContributorId != null
                && !context.Contributors.Any(p => p.Id == contributor.PrimaryContributorId && p.IsExcluded)
                && !context.Commits.Any(c => c.ContributorId == contributor.PrimaryContributorId)
                && !context.Contributors.Any(other => other.PrimaryContributorId == contributor.PrimaryContributorId
                    && context.Commits.Any(c => c.ContributorId == other.Id)))
            .ExecuteDeleteAsync(cancellationToken);
        await unused
            .Where(contributor => contributor.PrimaryContributorId == null
                && !contributor.IsExcluded
                && !context.Contributors.Any(other => other.PrimaryContributorId == contributor.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static (string Name, string Email) ResolveAuthor(Mailmap mailmap, GitCommit commit)
    {
        var (name, email) = mailmap.Resolve(commit.AuthorName.Trim(), commit.AuthorEmail.Trim());

        // Git allows both to be empty.
        email = email.Length > 0 ? email : name;
        name = name.Length > 0 ? name : email;
        return name.Length > 0
            ? (Truncate(name, 200), Truncate(email.ToLowerInvariant(), 320))
            : ("Unknown", "unknown");
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    private static string CreateFingerprint(string? mailmap, IEnumerable<string> patterns)
    {
        var input = $"{AnalysisVersion}\0{string.Join('\n', patterns)}\0{mailmap}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }

    private sealed record Import(int RepositoryId, Mailmap Mailmap)
    {
        public HashSet<string> NamedEmails { get; } = [];
    }
}
