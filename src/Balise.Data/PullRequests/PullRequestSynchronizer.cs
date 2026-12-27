using Balise.Core;
using Balise.Core.Entities;
using Balise.Core.Git;
using Balise.Core.Providers;
using Balise.Data.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Balise.Data.PullRequests;

/// <summary>
/// Imports pull requests that changed since the last sync, for repositories hosted by a supported provider. Each one
/// is saved separately, so that an import that is cut off, such as by a request limit, continues where it stopped.
/// </summary>
public sealed class PullRequestSynchronizer(
    IDbContextFactory<BaliseDbContext> contextFactory,
    DatabaseWriter writer,
    IEnumerable<IPullRequestProvider> providers,
    ITokenProtector tokenProtector,
    IOptions<BaliseOptions> options)
{
    /// <exception cref="ProviderException">The import stopped early; the message can be shown to the user.</exception>
    public async Task SyncAsync(
        int repositoryId, Action<SyncProgress>? onProgress, CancellationToken cancellationToken)
    {
        TrackedRepository repository;
        await using (var context = await contextFactory.CreateDbContextAsync(cancellationToken))
        {
            repository = await context.Repositories.AsNoTracking()
                .FirstAsync(r => r.Id == repositoryId, cancellationToken);
        }

        var provider = providers.FirstOrDefault(p => p.Supports(repository.Url));
        if (provider is null)
        {
            return;
        }

        var token = repository.ProtectedToken is null ? null : tokenProtector.Unprotect(repository.ProtectedToken);
        var import = new Import(repositoryId, provider, new GitRemote(repository.Url, repository.Username, token));
        var since = await StartAsync(repository, cancellationToken);
        var processed = 0;
        onProgress?.Invoke(new SyncProgress(0, 0, SyncStep.PullRequests));

        // Every page is requested by update time instead of page number: a pull request that is updated in the
        // meantime moves to the end, and would shift another one out of the next page.
        while (true)
        {
            var page = await provider.ListUpdatedAsync(import.Remote, since, cancellationToken);
            var stored = await LoadStoredAsync(repositoryId, page, cancellationToken);
            foreach (var pullRequest in page)
            {
                var known = stored.GetValueOrDefault(pullRequest.Number);
                if (known is null || known.UpdatedAt != pullRequest.UpdatedAt)
                {
                    await ImportAsync(import, pullRequest, known, cancellationToken);
                    onProgress?.Invoke(new SyncProgress(++processed, 0, SyncStep.PullRequests));
                }
            }

            if (page.Count < provider.PageSize)
            {
                return;
            }

            // A full page with a single update time would otherwise be requested forever.
            var last = page[^1].UpdatedAt;
            since = last > since ? last : since.AddMicroseconds(1);
        }
    }

    /// <summary>Determines where to continue. A longer history in the settings starts the import again.</summary>
    private async Task<DateTime> StartAsync(TrackedRepository repository, CancellationToken cancellationToken)
    {
        var history = options.Value.PullRequestHistory;
        var now = DateTime.UtcNow;
        var from = history < now - DateTime.UnixEpoch ? now - history : DateTime.UnixEpoch;
        if (repository.PullRequestsSyncedUntil is { } until && repository.PullRequestsSyncedFrom <= from)
        {
            return until;
        }

        await writer.WriteAsync(context => context.Repositories
            .Where(r => r.Id == repository.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.PullRequestsSyncedFrom, from)
                .SetProperty(r => r.PullRequestsSyncedUntil, from), cancellationToken), cancellationToken);
        return from;
    }

    private async Task<Dictionary<int, StoredPullRequest>> LoadStoredAsync(
        int repositoryId, IReadOnlyList<ProviderPullRequest> page, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var stored = new Dictionary<int, StoredPullRequest>();
        foreach (var numbers in page.Select(p => p.Number).Chunk(500))
        {
            var batch = await context.PullRequests
                .Where(p => p.RepositoryId == repositoryId && numbers.Contains(p.Number))
                .Select(p => new StoredPullRequest(p.Number, p.UpdatedAt, p.FirstCommitAt))
                .ToListAsync(cancellationToken);
            batch.ForEach(p => stored.Add(p.Number, p));
        }

        return stored;
    }

    /// <summary>Reads only the details that the state calls for, because requests are limited.</summary>
    private async Task ImportAsync(
        Import import, ProviderPullRequest pullRequest, StoredPullRequest? known, CancellationToken cancellationToken)
    {
        IReadOnlyList<ProviderCommit> commits = [];
        ProviderActivity? activity = null;
        if (pullRequest.State == PullRequestState.Merged)
        {
            var commitsTask = import.Provider.ListCommitsAsync(import.Remote, pullRequest.Number, cancellationToken);
            var activityTask = import.Provider.ReadActivityAsync(import.Remote, pullRequest.Number, cancellationToken);
            await Task.WhenAll(commitsTask, activityTask);
            (commits, activity) = (await commitsTask, await activityTask);
        }
        else if (pullRequest.State == PullRequestState.Open && known?.FirstCommitAt is null)
        {
            // The original commits can be gone after the merge, so the first date is stored beforehand.
            commits = await import.Provider.ListCommitsAsync(import.Remote, pullRequest.Number, cancellationToken);
        }

        await writer.WriteAsync(
            context => SaveAsync(context, import, pullRequest, commits, activity, cancellationToken), cancellationToken);
    }

    private static async Task SaveAsync(
        BaliseDbContext context,
        Import import,
        ProviderPullRequest source,
        IReadOnlyList<ProviderCommit> commits,
        ProviderActivity? activity,
        CancellationToken cancellationToken)
    {
        var accounts = await SaveAccountsAsync(context, import, source, commits, activity, cancellationToken);
        var firstCommitAt = await FindFirstCommitAsync(context, import.RepositoryId, commits, cancellationToken);

        var pullRequest = await context.PullRequests.FirstOrDefaultAsync(
            p => p.RepositoryId == import.RepositoryId && p.Number == source.Number, cancellationToken);
        if (pullRequest is null)
        {
            pullRequest = new PullRequest
            {
                RepositoryId = import.RepositoryId, Number = source.Number, Title = source.Title, Url = source.Url,
            };
            context.PullRequests.Add(pullRequest);
        }
        else
        {
            await context.PullRequestReviews
                .Where(r => r.PullRequestId == pullRequest.Id)
                .ExecuteDeleteAsync(cancellationToken);
        }

        pullRequest.Title = Truncate(source.Title, 500);
        pullRequest.Url = source.Url;
        pullRequest.State = source.State;
        pullRequest.Author = source.Author is null ? null : accounts[source.Author.Id];
        pullRequest.CreatedAt = source.CreatedAt;
        pullRequest.UpdatedAt = source.UpdatedAt;
        pullRequest.FirstCommitAt = Earliest(pullRequest.FirstCommitAt, firstCommitAt);
        pullRequest.ReadyAt = activity?.ReadyAt;
        pullRequest.MergedAt = source.State == PullRequestState.Merged
            ? activity?.MergedAt ?? source.MergedAt ?? source.UpdatedAt
            : null;
        pullRequest.Reviews.AddRange((activity?.Reviews ?? []).Select(r => new PullRequestReview
        {
            Reviewer = accounts[r.Reviewer.Id], Kind = r.Kind, SubmittedAt = r.SubmittedAt,
        }));
        await context.SaveChangesAsync(cancellationToken);

        await context.Repositories
            .Where(r => r.Id == import.RepositoryId)
            .ExecuteUpdateAsync(
                s => s.SetProperty(r => r.PullRequestsSyncedUntil, source.UpdatedAt), cancellationToken);
    }

    private static async Task<Dictionary<string, ProviderAccount>> SaveAccountsAsync(
        BaliseDbContext context,
        Import import,
        ProviderPullRequest source,
        IReadOnlyList<ProviderCommit> commits,
        ProviderActivity? activity,
        CancellationToken cancellationToken)
    {
        var users = (activity?.Reviews.Select(r => r.Reviewer) ?? [])
            .Append(source.Author)
            .OfType<ProviderUser>()
            .DistinctBy(u => u.Id)
            .ToList();
        var ids = users.Select(u => u.Id).Concat(commits.Select(c => c.Author?.Id).OfType<string>()).Distinct().ToList();
        var accounts = await context.ProviderAccounts
            .Where(a => a.Provider == import.Provider.Provider && ids.Contains(a.ExternalId))
            .ToDictionaryAsync(a => a.ExternalId, cancellationToken);

        foreach (var user in users)
        {
            var name = Truncate(user.Name, 200);
            if (accounts.TryGetValue(user.Id, out var account))
            {
                account.Name = name;
                continue;
            }

            account = new ProviderAccount
            {
                Provider = import.Provider.Provider, ExternalId = user.Id, Name = name, IsBot = user.IsApp,
            };
            accounts.Add(user.Id, account);
            context.ProviderAccounts.Add(account);
        }

        await MatchContributorsAsync(context, import.RepositoryId, accounts, users, commits, cancellationToken);
        return accounts;
    }

    /// <summary>
    /// Finds out which contributors the accounts belong to. Some providers reveal the email address of an account.
    /// Others only show it in commits, where they name both the account and the address.
    /// </summary>
    private static async Task MatchContributorsAsync(
        BaliseDbContext context,
        int repositoryId,
        Dictionary<string, ProviderAccount> accounts,
        IReadOnlyList<ProviderUser> users,
        IReadOnlyList<ProviderCommit> commits,
        CancellationToken cancellationToken)
    {
        var unmatched = commits
            .Where(c => c.Author is not null
                && accounts.TryGetValue(c.Author.Id, out var account)
                && account is { ContributorId: null })
            .DistinctBy(c => (c.Author!.Id, c.AuthorEmail))
            .ToList();
        foreach (var commit in unmatched)
        {
            var account = accounts[commit.Author!.Id];
            if (account.ContributorId is not null)
            {
                continue;
            }

            // A stored commit already takes the mailmap into account.
            account.ContributorId = await context.Commits
                .Where(c => c.RepositoryId == repositoryId && c.Sha == commit.Sha)
                .Select(c => (int?)c.ContributorId)
                .FirstOrDefaultAsync(cancellationToken)
                ?? await FindContributorAsync(context, commit.AuthorEmail, cancellationToken);
        }

        foreach (var user in users.Where(u => u.Email is not null && accounts[u.Id].ContributorId is null))
        {
            accounts[user.Id].ContributorId = await FindContributorAsync(context, user.Email, cancellationToken);
        }
    }

    private static Task<int?> FindContributorAsync(
        BaliseDbContext context, string? email, CancellationToken cancellationToken) =>
        context.Contributors
            .Where(c => c.Email == email)
            .Select(c => (int?)c.Id)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Finds the earliest commit date. A provider can give the date of the last rewrite, such as a rebase, so the
    /// author date is used for commits that Balise knows itself.
    /// </summary>
    private static async Task<DateTime?> FindFirstCommitAsync(
        BaliseDbContext context, int repositoryId, IReadOnlyList<ProviderCommit> commits, CancellationToken cancellationToken)
    {
        var first = commits.Select(c => (DateTime?)c.Date).Min();
        foreach (var batch in commits.Select(c => c.Sha).Chunk(500))
        {
            var authored = await context.Commits
                .Where(c => c.RepositoryId == repositoryId && batch.Contains(c.Sha))
                .MinAsync(c => (DateTime?)c.AuthoredAt, cancellationToken);
            first = Earliest(first, authored);
        }

        return first;
    }

    private static DateTime? Earliest(DateTime? a, DateTime? b) => a is null || b < a ? b ?? a : a;

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    private sealed record Import(int RepositoryId, IPullRequestProvider Provider, GitRemote Remote);

    private sealed record StoredPullRequest(int Number, DateTime UpdatedAt, DateTime? FirstCommitAt);
}
