namespace Balise.Core.Entities;

/// <summary>A commit author, identified by email across all repositories.</summary>
public class Contributor
{
    public int Id { get; set; }

    public required string Name { get; set; }

    /// <summary>The lower-case email address.</summary>
    public required string Email { get; set; }

    /// <summary>
    /// The contributor this identity is linked to, or null when it is a primary identity itself. A linked
    /// identity never has other identities linked to it.
    /// </summary>
    public int? PrimaryContributorId { get; set; }

    /// <summary>
    /// Whether this contributor's commits are left out of all statistics. Only has meaning on a primary identity,
    /// where it also applies to the identities linked to it.
    /// </summary>
    public bool IsExcluded { get; set; }
}
