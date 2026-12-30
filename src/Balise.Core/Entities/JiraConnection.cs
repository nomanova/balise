namespace Balise.Core.Entities;

/// <summary>The Jira Cloud site that issues are read from. There is at most one.</summary>
public class JiraConnection
{
    public int Id { get; set; }

    /// <summary>The address of the site, such as "https://example.atlassian.net".</summary>
    public required string Url { get; set; }

    /// <summary>Atlassian's permanent ID of the site, which its API uses.</summary>
    public required string CloudId { get; set; }

    /// <summary>The email address of the account that the token belongs to.</summary>
    public required string Email { get; set; }

    /// <summary>The API token, encrypted. Never holds plain text.</summary>
    public required string ProtectedToken { get; set; }

    /// <summary>The names of the statuses that mean that someone is working on an issue, or did so.</summary>
    public List<string> StartStatuses { get; set; } = [];

    public DateTime? LastSyncedAt { get; set; }

    /// <summary>Why the last import of issues failed, or null when it completed.</summary>
    public string? LastError { get; set; }
}
