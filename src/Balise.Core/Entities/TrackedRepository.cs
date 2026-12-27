namespace Balise.Core.Entities;

/// <summary>A git repository registered in Balise.</summary>
public class TrackedRepository
{
    public int Id { get; set; }

    public required string Name { get; set; }

    public required string Url { get; set; }

    public string? Username { get; set; }

    /// <summary>The access token, encrypted. Never holds plain text.</summary>
    public string? ProtectedToken { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>The remote's default branch as of the last sync, or null when not synced or empty.</summary>
    public string? DefaultBranch { get; set; }

    public SyncStatus Status { get; set; }

    /// <summary>Set while a sync is waiting to start. Can be set during a running sync to request a follow-up run.</summary>
    public DateTime? SyncRequestedAt { get; set; }

    public DateTime? LastSyncStartedAt { get; set; }

    public DateTime? LastSyncSucceededAt { get; set; }

    public string? LastError { get; set; }

    /// <summary>
    /// Identifies the settings the stored commits were analysed with. When it no longer matches,
    /// all commits are analysed again.
    /// </summary>
    public string? AnalysisFingerprint { get; set; }

    /// <summary>
    /// The oldest update time from which pull requests are imported, or null when none were imported yet.
    /// </summary>
    public DateTime? PullRequestsSyncedFrom { get; set; }

    /// <summary>All pull requests updated before this time are stored. The next import continues here.</summary>
    public DateTime? PullRequestsSyncedUntil { get; set; }

    /// <summary>Why the last import of pull requests stopped early, or null when it completed.</summary>
    public string? PullRequestError { get; set; }
}
