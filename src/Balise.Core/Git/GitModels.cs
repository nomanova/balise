namespace Balise.Core.Git;

/// <param name="Token">The plain-text access token, or null for anonymous access.</param>
public sealed record GitRemote(string Url, string? Username = null, string? Token = null)
{
    // Keeps the token out of logs and exception messages.
    public override string ToString() => Url;
}

/// <summary>The tip of a remote's default branch.</summary>
public sealed record GitHead(string Branch, string Sha);

public sealed record GitCommit(
    string Sha,
    string AuthorName,
    string AuthorEmail,
    DateTimeOffset AuthoredAt,
    int LinesAdded,
    int LinesRemoved,
    int FilesChanged,
    bool IsMerge);

/// <summary>A git operation failed for a reason that can be shown to the user.</summary>
public class GitException(string message, Exception? innerException = null) : Exception(message, innerException);
