using Balise.Core.Entities;

namespace Balise.Core.Providers;

/// <param name="IsApp">Whether the provider itself marks the account as an app instead of a person.</param>
/// <param name="Email">The lower-case email address, or null when the provider does not reveal it.</param>
public sealed record ProviderUser(string Id, string Name, bool IsApp, string? Email = null);

/// <param name="MergedAt">When it was merged, as far as the list shows. The activity can be more precise.</param>
public sealed record ProviderPullRequest(
    int Number,
    string Title,
    string Url,
    PullRequestState State,
    ProviderUser? Author,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? MergedAt);

/// <param name="Author">The account of the author, or null when the provider does not name it.</param>
public sealed record ProviderCommit(string Sha, DateTime Date, string? AuthorEmail, ProviderUser? Author);

public sealed record ProviderReview(ProviderUser Reviewer, ReviewKind Kind, DateTime SubmittedAt);

/// <param name="ReadyAt">When a draft was last marked as ready, or null when it never was a draft.</param>
/// <param name="MergedAt">When it was merged, or null when the activity does not show it.</param>
public sealed record ProviderActivity(
    DateTime? ReadyAt, DateTime? MergedAt, IReadOnlyList<ProviderReview> Reviews);

/// <summary>A request to a provider failed for a reason that can be shown to the user.</summary>
public class ProviderException(string message, Exception? innerException = null) : Exception(message, innerException);
