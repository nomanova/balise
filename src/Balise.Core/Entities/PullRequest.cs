namespace Balise.Core.Entities;

public enum PullRequestState
{
    Open = 0,
    Merged = 1,
    Declined = 2,
}

/// <summary>A pull request as last seen at the provider. Reviews are only stored once it is merged, and
/// open ones only when the provider tells when they were updated.</summary>
public class PullRequest
{
    public long Id { get; set; }

    public int RepositoryId { get; set; }

    public TrackedRepository? Repository { get; set; }

    /// <summary>The provider's number, which is unique within the repository.</summary>
    public int Number { get; set; }

    public required string Title { get; set; }

    public required string Url { get; set; }

    public PullRequestState State { get; set; }

    public int? AuthorId { get; set; }

    public ProviderAccount? Author { get; set; }

    /// <summary>
    /// The earliest commit date seen, or null when unknown. A merge can replace the original commits, in which case
    /// this can be later than <see cref="CreatedAt"/>.
    /// </summary>
    public DateTime? FirstCommitAt { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>When a draft was last marked as ready for review, or null when it never was a draft.</summary>
    public DateTime? ReadyAt { get; set; }

    public DateTime? MergedAt { get; set; }

    /// <summary>The provider's own update time, used to recognise pull requests that did not change.</summary>
    public DateTime UpdatedAt { get; set; }

    public List<PullRequestReview> Reviews { get; set; } = [];
}
