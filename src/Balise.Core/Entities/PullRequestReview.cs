namespace Balise.Core.Entities;

public enum ReviewKind
{
    Comment = 0,
    Approval = 1,
    ChangesRequested = 2,
}

/// <summary>
/// A single review action on a pull request. All actions are stored, including those by the author and by bots:
/// which ones count is decided when reading, so that exclusions apply immediately.
/// </summary>
public class PullRequestReview
{
    public long Id { get; set; }

    public long PullRequestId { get; set; }

    public int ReviewerId { get; set; }

    public ProviderAccount? Reviewer { get; set; }

    public ReviewKind Kind { get; set; }

    public DateTime SubmittedAt { get; set; }
}
