using Balise.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Balise.Data.Projects;

/// <summary>The input is invalid; the message can be shown to the user.</summary>
public class InvalidProjectException(string message) : Exception(message);

public sealed class ProjectService(IDbContextFactory<BaliseDbContext> contextFactory, DatabaseWriter writer)
{
    /// <summary>Lists all projects with their repositories, both by name.</summary>
    public async Task<List<Project>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.Projects.AsNoTracking()
            .Include(p => p.Repositories.OrderBy(r => r.Name))
            .OrderBy(p => p.Name)
            .ToListAsync(cancellationToken);
    }

    /// <param name="repositoryIds">The repositories in the project. Those that no longer exist are skipped.</param>
    public async Task<int> AddAsync(
        string? name, IReadOnlyCollection<int> repositoryIds, CancellationToken cancellationToken = default)
    {
        var project = new Project { Name = "" };
        await writer.WriteAsync(async context =>
        {
            context.Projects.Add(project);
            await SaveAsync(context, project, name, repositoryIds, cancellationToken);
        }, cancellationToken);
        return project.Id;
    }

    /// <param name="repositoryIds">Replaces the repositories in the project. Those that no longer exist are skipped.</param>
    public Task UpdateAsync(
        int id, string? name, IReadOnlyCollection<int> repositoryIds, CancellationToken cancellationToken = default) =>
        writer.WriteAsync(async context =>
        {
            var project = await context.Projects.Include(p => p.Repositories)
                .FirstOrDefaultAsync(p => p.Id == id, cancellationToken)
                ?? throw new InvalidProjectException("This project no longer exists.");
            await SaveAsync(context, project, name, repositoryIds, cancellationToken);
        }, cancellationToken);

    /// <summary>Deletes a project, but not its repositories.</summary>
    public Task DeleteAsync(int id, CancellationToken cancellationToken = default) =>
        writer.WriteAsync(
            context => context.Projects.Where(p => p.Id == id).ExecuteDeleteAsync(cancellationToken), cancellationToken);

    private static async Task SaveAsync(
        BaliseDbContext context, Project project, string? name, IReadOnlyCollection<int> repositoryIds,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidProjectException("Enter a name.");
        }

        project.Name = name.Trim();

        // Compared in memory, because databases differ in whether they ignore case.
        var otherNames = await context.Projects
            .Where(p => p.Id != project.Id)
            .Select(p => p.Name)
            .ToListAsync(cancellationToken);
        if (otherNames.Contains(project.Name, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidProjectException("There is already a project with this name.");
        }

        project.Repositories = await context.Repositories
            .Where(r => repositoryIds.Contains(r.Id))
            .ToListAsync(cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }
}
