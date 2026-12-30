namespace Balise.Core.Entities;

/// <summary>A Jira issue that a pull request refers to, as last seen in Jira.</summary>
public class Issue
{
    public int Id { get; set; }

    /// <summary>Jira's permanent ID. The key changes when an issue moves to another project.</summary>
    public required string ExternalId { get; set; }

    /// <summary>The key in capitals, such as "WEB-12".</summary>
    public required string Key { get; set; }

    public required string Type { get; set; }

    public required string Status { get; set; }

    /// <summary>The status that the issue was created with.</summary>
    public required string InitialStatus { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Jira's own update time, used to recognise issues that did not change.</summary>
    public DateTime UpdatedAt { get; set; }

    public List<IssueStatusChange> StatusChanges { get; set; } = [];
}

public class IssueStatusChange
{
    public long Id { get; set; }

    public int IssueId { get; set; }

    public required string FromStatus { get; set; }

    public required string ToStatus { get; set; }

    public DateTime ChangedAt { get; set; }
}
