namespace Balise.Core.Entities;

public enum GitProvider
{
    Bitbucket = 1,
}

/// <summary>A user account at a git provider. Providers do not reveal its email address.</summary>
public class ProviderAccount
{
    public int Id { get; set; }

    public GitProvider Provider { get; set; }

    /// <summary>The provider's permanent ID of the account.</summary>
    public required string ExternalId { get; set; }

    public required string Name { get; set; }

    /// <summary>
    /// Whether the account's pull requests and reviews are left out. Set for app accounts when they are first seen,
    /// and only changed by users after that.
    /// </summary>
    public bool IsBot { get; set; }

    /// <summary>The contributor whose commits this account made, or null when not known. Can be a linked identity.</summary>
    public int? ContributorId { get; set; }

    public Contributor? Contributor { get; set; }
}
