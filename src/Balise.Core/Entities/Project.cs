namespace Balise.Core.Entities;

/// <summary>A named group of repositories. A repository can be in several projects.</summary>
public class Project
{
    public int Id { get; set; }

    public required string Name { get; set; }

    public List<TrackedRepository> Repositories { get; set; } = [];
}
