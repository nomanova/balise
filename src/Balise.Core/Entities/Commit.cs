namespace Balise.Core.Entities;

/// <summary>A commit on a repository's default branch.</summary>
public class Commit
{
    public long Id { get; set; }

    public int RepositoryId { get; set; }

    public TrackedRepository? Repository { get; set; }

    public int ContributorId { get; set; }

    public Contributor? Contributor { get; set; }

    public required string Sha { get; set; }

    public DateTime AuthoredAt { get; set; }

    /// <summary>The calendar date on the author's own clock, used for all grouping by date.</summary>
    public DateOnly AuthorDate { get; set; }

    public int LinesAdded { get; set; }

    public int LinesRemoved { get; set; }

    public int FilesChanged { get; set; }

    public bool IsMerge { get; set; }
}
