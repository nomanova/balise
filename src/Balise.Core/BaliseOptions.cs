namespace Balise.Core;

/// <summary>Settings from the "Balise" configuration section.</summary>
public sealed class BaliseOptions
{
    public const string SectionName = "Balise";

    /// <summary>Holds the database, clones and encryption keys. Relative paths start at the content root.</summary>
    public string DataDirectory { get; set; } = "data";

    public int MaxConcurrentSyncs { get; set; } = 2;

    /// <summary>Time between automatic syncs of a repository. Zero turns automatic syncs off.</summary>
    public TimeSpan SyncInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How far back pull requests are imported, by the date of their last update.</summary>
    public TimeSpan PullRequestHistory { get; set; } = TimeSpan.FromDays(365);

    /// <summary>Glob patterns for files that do not count towards lines added and removed.</summary>
    public List<string> ExcludedFilePatterns { get; set; } = [];

    public string ClonesDirectory => Path.Combine(DataDirectory, "clones");

    public string KeysDirectory => Path.Combine(DataDirectory, "keys");

    public string DatabasePath => Path.Combine(DataDirectory, "balise.db");

    public string GetClonePath(int repositoryId) => Path.Combine(ClonesDirectory, $"{repositoryId}.git");
}
