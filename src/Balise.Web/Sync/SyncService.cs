using System.Collections.Concurrent;
using System.Threading.Channels;
using Balise.Core;
using Balise.Core.Entities;
using Balise.Core.Git;
using Balise.Core.Providers;
using Balise.Data;
using Balise.Data.Issues;
using Balise.Data.PullRequests;
using Balise.Data.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Balise.Web.Sync;

/// <summary>
/// Runs repository syncs in the background. Every trigger goes through <see cref="RequestAsync"/>, which
/// stores the request in the database so that it survives a restart. A repository never has more than one
/// sync running; requests that arrive meanwhile result in a single follow-up run.
/// </summary>
public sealed class SyncService(
    IDbContextFactory<BaliseDbContext> contextFactory,
    RepositorySynchronizer synchronizer,
    PullRequestSynchronizer pullRequestSynchronizer,
    IssueSynchronizer issueSynchronizer,
    IOptions<BaliseOptions> options,
    ILogger<SyncService> logger) : BackgroundService
{
    private static readonly TimeSpan MaxCheckInterval = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<int, ActiveSync> _active = new();

    // Holds at most one signal: several requests need only one check for work.
    private readonly Channel<bool> _signal = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    // Keeps a sync from starting while its repository is being removed.
    private readonly SemaphoreSlim _startLock = new(1, 1);

    /// <summary>Raised on a background thread when a sync's status or progress changes.</summary>
    public event Action? Changed;

    public SyncProgress? GetProgress(int repositoryId) =>
        _active.TryGetValue(repositoryId, out var sync) ? sync.Progress : null;

    /// <summary>Requests a sync of every repository, such as after connecting to Jira.</summary>
    public async Task RequestAllAsync(CancellationToken cancellationToken = default)
    {
        List<int> ids;
        await using (var context = await contextFactory.CreateDbContextAsync(cancellationToken))
        {
            ids = await context.Repositories.Select(r => r.Id).ToListAsync(cancellationToken);
        }

        foreach (var id in ids)
        {
            await RequestAsync(id, cancellationToken);
        }
    }

    /// <summary>Requests a sync and returns without waiting for it.</summary>
    public async Task RequestAsync(int repositoryId, CancellationToken cancellationToken = default)
    {
        await using (var context = await contextFactory.CreateDbContextAsync(cancellationToken))
        {
            var now = DateTime.UtcNow;
            await context.Repositories
                .Where(r => r.Id == repositoryId && r.SyncRequestedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.SyncRequestedAt, now), cancellationToken);
        }

        _signal.Writer.TryWrite(true);
        NotifyChanged();
    }

    /// <summary>Stops a running sync and removes the repository with everything stored for it.</summary>
    public async Task RemoveRepositoryAsync(int repositoryId, CancellationToken cancellationToken = default)
    {
        await _startLock.WaitAsync(cancellationToken);
        try
        {
            if (_active.TryGetValue(repositoryId, out var sync))
            {
                await sync.CancelAsync();
                await sync.Completion;
            }

            await synchronizer.DeleteAsync(repositoryId, cancellationToken);
        }
        finally
        {
            _startLock.Release();
        }

        NotifyChanged();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var recovered = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!recovered)
                {
                    await RequeueInterruptedAsync(stoppingToken);
                    recovered = true;
                }

                await RequestDueAsync(stoppingToken);
                await StartRequestedAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Checking for repositories to sync failed; trying again later");
            }

            await WaitForSignalAsync(stoppingToken);
        }

        await Task.WhenAll(_active.Values.Select(s => s.Completion));
    }

    private async Task WaitForSignalAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.SyncInterval;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(interval > TimeSpan.Zero && interval < MaxCheckInterval ? interval : MaxCheckInterval);
        try
        {
            await _signal.Reader.ReadAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // Time for the next periodic check, or shutting down.
        }
    }

    /// <summary>A sync still marked as running at startup was cut off when the application stopped.</summary>
    private async Task RequeueInterruptedAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var now = DateTime.UtcNow;
        await context.Repositories
            .Where(r => r.Status == SyncStatus.Running)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, SyncStatus.NotSynced)
                .SetProperty(r => r.SyncRequestedAt, now), cancellationToken);
    }

    private async Task RequestDueAsync(CancellationToken cancellationToken)
    {
        var interval = options.Value.SyncInterval;
        if (interval <= TimeSpan.Zero)
        {
            return;
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var now = DateTime.UtcNow;
        var dueBefore = now - interval;
        await context.Repositories
            .Where(r => r.SyncRequestedAt == null
                && r.Status != SyncStatus.Running
                && (r.LastSyncStartedAt == null || r.LastSyncStartedAt <= dueBefore))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.SyncRequestedAt, now), cancellationToken);
    }

    private async Task StartRequestedAsync(CancellationToken stoppingToken)
    {
        await _startLock.WaitAsync(stoppingToken);
        try
        {
            var capacity = Math.Max(1, options.Value.MaxConcurrentSyncs) - _active.Count;
            if (capacity <= 0)
            {
                return;
            }

            await using var context = await contextFactory.CreateDbContextAsync(stoppingToken);
            var active = _active.Keys.ToList();
            var requested = await context.Repositories
                .Where(r => r.SyncRequestedAt != null && !active.Contains(r.Id))
                .OrderBy(r => r.SyncRequestedAt)
                .Select(r => r.Id)
                .Take(capacity)
                .ToListAsync(stoppingToken);

            foreach (var repositoryId in requested)
            {
                // Clearing the request first means that a request during the sync leads to another run.
                var now = DateTime.UtcNow;
                await context.Repositories
                    .Where(r => r.Id == repositoryId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(r => r.SyncRequestedAt, (DateTime?)null)
                        .SetProperty(r => r.Status, SyncStatus.Running)
                        .SetProperty(r => r.LastSyncStartedAt, now), stoppingToken);

                var sync = new ActiveSync(CancellationTokenSource.CreateLinkedTokenSource(stoppingToken));
                _active[repositoryId] = sync;
                sync.Completion = Task.Run(() => RunAsync(repositoryId, sync), CancellationToken.None);
            }

            if (requested.Count > 0)
            {
                NotifyChanged();
            }
        }
        finally
        {
            _startLock.Release();
        }
    }

    private async Task RunAsync(int repositoryId, ActiveSync sync)
    {
        try
        {
            string? error = null;
            string? pullRequestError = null;
            try
            {
                logger.LogInformation("Syncing repository {RepositoryId}", repositoryId);
                await synchronizer.SyncAsync(repositoryId, ReportProgress, sync.Cancellation.Token);
                pullRequestError = await SyncPullRequestsAsync(repositoryId, ReportProgress, sync.Cancellation.Token);
                await SyncIssuesAsync(repositoryId, ReportProgress, sync.Cancellation.Token);
                logger.LogInformation("Synced repository {RepositoryId}", repositoryId);
            }
            catch (Exception) when (sync.Cancellation.IsCancellationRequested)
            {
                // The repository is being removed, or the application is stopping. In the latter case the
                // status stays "running", so that the sync is picked up again at the next start.
                return;
            }
            catch (GitException exception)
            {
                logger.LogWarning(exception, "Syncing repository {RepositoryId} failed", repositoryId);
                error = exception.Message;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Syncing repository {RepositoryId} failed unexpectedly", repositoryId);
                error = "An unexpected error occurred. See the application log for details.";
            }

            await SaveResultAsync(repositoryId, error, pullRequestError);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Saving the sync result of repository {RepositoryId} failed", repositoryId);
        }
        finally
        {
            _active.TryRemove(repositoryId, out _);
            sync.Cancellation.Dispose();
            _signal.Writer.TryWrite(true);
            NotifyChanged();
        }

        void ReportProgress(SyncProgress progress)
        {
            sync.Progress = progress;
            NotifyChanged();
        }
    }

    /// <summary>
    /// Imports pull requests and returns why that failed, if it did. This does not fail the sync, because the
    /// commits are up to date by then.
    /// </summary>
    private async Task<string?> SyncPullRequestsAsync(
        int repositoryId, Action<SyncProgress> onProgress, CancellationToken cancellationToken)
    {
        try
        {
            await pullRequestSynchronizer.SyncAsync(repositoryId, onProgress, cancellationToken);
            return null;
        }
        catch (ProviderException exception)
        {
            logger.LogWarning(exception, "Importing pull requests of repository {RepositoryId} stopped", repositoryId);
            return exception.Message;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Importing pull requests of repository {RepositoryId} failed", repositoryId);
            return "An unexpected error occurred. See the application log for details.";
        }
    }

    /// <summary>
    /// Imports the issues of the pull requests stored so far. A failure does not fail the sync, and is shown with the
    /// connection to Jira.
    /// </summary>
    private async Task SyncIssuesAsync(
        int repositoryId, Action<SyncProgress> onProgress, CancellationToken cancellationToken)
    {
        try
        {
            await issueSynchronizer.SyncAsync(repositoryId, onProgress, cancellationToken);
        }
        catch (Exception exception) when (exception is ProviderException or GitException)
        {
            logger.LogWarning(exception, "Importing issues of repository {RepositoryId} stopped", repositoryId);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Importing issues of repository {RepositoryId} failed", repositoryId);
        }
    }

    /// <param name="pullRequestError">Only stored when the sync succeeded: otherwise pull requests were not reached.</param>
    private async Task SaveResultAsync(int repositoryId, string? error, string? pullRequestError)
    {
        await using var context = await contextFactory.CreateDbContextAsync();
        var repository = context.Repositories.Where(r => r.Id == repositoryId);
        if (error is null)
        {
            var now = DateTime.UtcNow;
            await repository.ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, SyncStatus.Succeeded)
                .SetProperty(r => r.LastSyncSucceededAt, now)
                .SetProperty(r => r.LastError, (string?)null)
                .SetProperty(r => r.PullRequestError, pullRequestError));
        }
        else
        {
            await repository.ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, SyncStatus.Failed)
                .SetProperty(r => r.LastError, error));
        }
    }

    private void NotifyChanged()
    {
        foreach (var handler in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception exception)
            {
                // A page that is just closing must not affect the sync.
                logger.LogDebug(exception, "A sync status listener failed");
            }
        }
    }

    private sealed class ActiveSync(CancellationTokenSource cancellation)
    {
        public CancellationTokenSource Cancellation { get; } = cancellation;

        public Task Completion { get; set; } = Task.CompletedTask;

        public volatile SyncProgress? Progress;

        public async Task CancelAsync()
        {
            try
            {
                await Cancellation.CancelAsync();
            }
            catch (ObjectDisposedException)
            {
                // The sync finished in the meantime.
            }
        }
    }
}
