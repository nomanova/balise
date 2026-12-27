using System.Collections.Concurrent;
using LibGit2Sharp;
using LibGit2Sharp.Handlers;

namespace Balise.Core.Git;

/// <summary>Git access through LibGit2Sharp, so that no git installation is needed on the host.</summary>
public sealed class LibGit2GitClient : IGitClient
{
    private const string RemoteName = "origin";
    private const string DefaultUsername = "x-access-token";
    private const int MaxParallelReads = 4;

    private const string RedirectedMessage = "The server redirected to another host, so the token was not sent.";
    private const string RejectedMessage = "The server rejected the username or token, or the repository does not exist.";

    public Task<GitHead?> FetchAsync(GitRemote remote, string clonePath, CancellationToken cancellationToken) =>
        Run(() => Fetch(remote, clonePath, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<string>> ListCommitsAsync(
        string clonePath, string sha, CancellationToken cancellationToken) =>
        Run<IReadOnlyList<string>>(() =>
        {
            using var repository = new Repository(clonePath);
            var filter = new CommitFilter { IncludeReachableFrom = sha, SortBy = CommitSortStrategies.Time };
            var shas = new List<string>();
            foreach (var commit in repository.Commits.QueryBy(filter))
            {
                cancellationToken.ThrowIfCancellationRequested();
                shas.Add(commit.Sha);
            }

            return shas;
        }, cancellationToken);

    public Task<IReadOnlyList<GitCommit>> ReadCommitsAsync(
        string clonePath, IReadOnlyList<string> shas, LineCountFilter filter, CancellationToken cancellationToken) =>
        Run<IReadOnlyList<GitCommit>>(() =>
        {
            var commits = new GitCommit[shas.Count];
            var options = new ParallelOptions
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = Math.Min(MaxParallelReads, Environment.ProcessorCount),
            };

            // Repository instances are not thread-safe, so every worker opens its own.
            Parallel.ForEach(
                Partitioner.Create(Enumerable.Range(0, shas.Count), EnumerablePartitionerOptions.NoBuffering),
                options,
                () => new Repository(clonePath),
                (index, _, repository) =>
                {
                    commits[index] = ReadCommit(repository, shas[index], filter);
                    return repository;
                },
                repository => repository.Dispose());

            return commits;
        }, cancellationToken);

    public Task<string?> ReadFileAsync(
        string clonePath, string sha, string path, CancellationToken cancellationToken) =>
        Run(() =>
        {
            using var repository = new Repository(clonePath);
            var entry = repository.Lookup<Commit>(sha)?.Tree[path];
            return entry is { TargetType: TreeEntryTargetType.Blob, Mode: not Mode.SymbolicLink }
                ? ((Blob)entry.Target).GetContentText()
                : null;
        }, cancellationToken);

    private static GitHead? Fetch(GitRemote remote, string clonePath, CancellationToken cancellationToken)
    {
        var credentials = CreateCredentialsHandler(remote);
        var references = (credentials is null
            ? Repository.ListRemoteReferences(remote.Url)
            : Repository.ListRemoteReferences(remote.Url, credentials)).ToList();

        if (FindDefaultBranch(references) is not { } branch)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var repository = OpenOrCreate(remote.Url, clonePath);
        var trackingReference = $"refs/remotes/{RemoteName}/{branch}";
        var options = new FetchOptions
        {
            CredentialsProvider = credentials,
            TagFetchMode = TagFetchMode.None,
            OnTransferProgress = _ => !cancellationToken.IsCancellationRequested,
        };

        try
        {
            repository.Network.Fetch(RemoteName, [$"+refs/heads/{branch}:{trackingReference}"], options);
        }
        catch (LibGit2SharpException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        var tip = repository.Refs[trackingReference]?.ResolveToDirectReference()?.TargetIdentifier
            ?? throw new GitException($"The default branch '{branch}' could not be fetched.");
        return new GitHead(branch, tip);
    }

    private static string? FindDefaultBranch(List<Reference> references)
    {
        const string prefix = "refs/heads/";
        var branches = references.Where(r => r.CanonicalName.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        if (branches.Count == 0)
        {
            return null;
        }

        var head = references.FirstOrDefault(r => r.CanonicalName == "HEAD");
        if (head is SymbolicReference symbolic
            && symbolic.TargetIdentifier.StartsWith(prefix, StringComparison.Ordinal)
            && branches.Any(b => b.CanonicalName == symbolic.TargetIdentifier))
        {
            return symbolic.TargetIdentifier[prefix.Length..];
        }

        // Older servers only report the commit HEAD points to, which several branches can share.
        var candidates = branches
            .Where(b => head is null || b.TargetIdentifier == head.TargetIdentifier)
            .Select(b => b.CanonicalName[prefix.Length..])
            .ToList();
        return candidates.Find(b => b == "main")
            ?? candidates.Find(b => b == "master")
            ?? candidates.FirstOrDefault()
            ?? throw new GitException("The default branch of the repository could not be determined.");
    }

    private static Repository OpenOrCreate(string url, string clonePath)
    {
        if (Repository.IsValid(clonePath))
        {
            // Downloads cut off by a crash are never resumed and would pile up.
            foreach (var file in Directory.EnumerateFiles(Path.Combine(clonePath, "objects", "pack"), "pack_git2_*"))
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }

            return new Repository(clonePath);
        }

        // An invalid directory is left over from an interrupted first sync and holds nothing of value.
        CloneDirectory.Delete(clonePath);
        Repository.Init(clonePath, isBare: true);
        var repository = new Repository(clonePath);
        repository.Network.Remotes.Add(RemoteName, url);
        return repository;
    }

    private static CredentialsHandler? CreateCredentialsHandler(GitRemote remote)
    {
        if (string.IsNullOrEmpty(remote.Token))
        {
            return null;
        }

        var host = new Uri(remote.Url).Authority;
        var username = string.IsNullOrWhiteSpace(remote.Username) ? DefaultUsername : remote.Username;
        var attempted = 0;
        return (url, _, _) =>
        {
            // Never send the token to another server that the repository URL redirects to.
            if (!Uri.TryCreate(url, UriKind.Absolute, out var requested)
                || requested.Scheme != Uri.UriSchemeHttps
                || !string.Equals(requested.Authority, host, StringComparison.OrdinalIgnoreCase))
            {
                throw new GitException(RedirectedMessage);
            }

            // Listing and fetching each authenticate; more requests than that mean the token was refused.
            if (Interlocked.Increment(ref attempted) > 4)
            {
                throw new GitException(RejectedMessage);
            }

            return new UsernamePasswordCredentials { Username = username, Password = remote.Token };
        };
    }

    private static GitCommit ReadCommit(Repository repository, string sha, LineCountFilter filter)
    {
        var commit = repository.Lookup<Commit>(sha) ?? throw new GitException($"Commit {sha} was not found.");
        var parents = commit.Parents.Take(2).ToList();
        var isMerge = parents.Count > 1;
        int added = 0, removed = 0, files = 0;

        if (!isMerge)
        {
            var options = new CompareOptions { ContextLines = 0, Similarity = SimilarityOptions.Renames };
            using var patch = repository.Diff.Compare<Patch>(parents.FirstOrDefault()?.Tree, commit.Tree, options);
            foreach (var change in patch)
            {
                files++;
                if (!change.IsBinaryComparison && filter.Counts(change.Path))
                {
                    added += change.LinesAdded;
                    removed += change.LinesDeleted;
                }
            }
        }

        var author = commit.Author;
        return new GitCommit(sha, author.Name, author.Email, author.When, added, removed, files, isMerge);
    }

    private static async Task<T> Run<T>(Func<T> action, CancellationToken cancellationToken)
    {
        try
        {
            // LibGit2Sharp is synchronous and its work can take minutes, so keep it off the thread pool's queue.
            return await Task.Factory.StartNew(
                action, cancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        catch (LibGit2SharpException exception)
        {
            throw new GitException(Describe(exception), exception);
        }
    }

    private static string Describe(LibGit2SharpException exception)
    {
        // Errors raised by the credentials handler pass through libgit2 with only their message.
        var message = exception.Message;
        if (message is RedirectedMessage or RejectedMessage)
        {
            return message;
        }

        if (message.Contains("authentication", StringComparison.OrdinalIgnoreCase)
            || message.Contains("401", StringComparison.Ordinal)
            || message.Contains("403", StringComparison.Ordinal))
        {
            return "Access was denied. The repository does not exist, or it is private and needs a valid access token.";
        }

        return message.Contains("404", StringComparison.Ordinal)
            ? "The repository was not found, or the token has no access to it."
            : $"Git error: {message}";
    }
}
