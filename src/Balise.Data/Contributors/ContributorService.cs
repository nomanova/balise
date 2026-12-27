using Balise.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Balise.Data.Contributors;

/// <summary>The contributor cannot be changed this way; the message can be shown to the user.</summary>
public class InvalidContributorChangeException(string message) : Exception(message);

/// <param name="Linked">The other identities of the same person.</param>
public sealed record ContributorIdentities(Contributor Primary, IReadOnlyList<Contributor> Linked);

/// <summary>
/// Links the identities of one person to a primary identity, and excludes people from the statistics. Commits keep
/// the identity they were made with, so both can be undone.
/// </summary>
public sealed class ContributorService(IDbContextFactory<BaliseDbContext> contextFactory, DatabaseWriter writer)
{
    /// <summary>Finds a person by any of their identities.</summary>
    public async Task<ContributorIdentities?> FindAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var primaryIds = context.Contributors.Where(c => c.Id == id).Select(c => c.PrimaryContributorId ?? c.Id);
        var identities = await context.Contributors.AsNoTracking()
            .Where(c => primaryIds.Contains(c.PrimaryContributorId ?? c.Id))
            .OrderBy(c => c.Email)
            .ToListAsync(cancellationToken);

        var primary = identities.Find(c => c.PrimaryContributorId is null);
        return primary is null ? null : new ContributorIdentities(primary, identities.Where(c => c != primary).ToList());
    }

    /// <summary>Lists the contributors that can be linked to a primary contributor, those with the same name first.</summary>
    public async Task<List<Contributor>> ListLinkableAsync(
        Contributor primary, CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var contributors = await context.Contributors.AsNoTracking()
            .Where(c => c.PrimaryContributorId == null && c.Id != primary.Id)
            .ToListAsync(cancellationToken);
        return contributors
            .OrderByDescending(c => string.Equals(c.Name, primary.Name, StringComparison.OrdinalIgnoreCase))
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Email, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Lists the primary contributors that are excluded from the statistics.</summary>
    public async Task<List<Contributor>> ListExcludedAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.Contributors.AsNoTracking()
            .Where(c => c.PrimaryContributorId == null && c.IsExcluded)
            .OrderBy(c => c.Name)
            .ThenBy(c => c.Email)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Leaves the commits of all of a person's identities out of the statistics, or counts them again.</summary>
    /// <param name="id">Any of the person's identities.</param>
    public Task SetExcludedAsync(int id, bool isExcluded, CancellationToken cancellationToken = default) =>
        writer.WriteAsync(async context =>
        {
            var contributor = await GetAsync(context, id, cancellationToken);
            await UpdateExcludedAsync(
                context, contributor.PrimaryContributorId ?? contributor.Id, isExcluded, cancellationToken);
        }, cancellationToken);

    /// <summary>
    /// Links a contributor, along with any identities already linked to it, to a primary contributor.
    /// Whether they are excluded from then on depends on that primary contributor.
    /// </summary>
    public Task LinkAsync(int id, int primaryId, CancellationToken cancellationToken = default) =>
        writer.WriteAsync(async context =>
        {
            if (id == primaryId)
            {
                throw new InvalidContributorChangeException("A contributor cannot be linked to itself.");
            }

            var contributor = await GetAsync(context, id, cancellationToken);
            var primary = await GetAsync(context, primaryId, cancellationToken);
            if (contributor.PrimaryContributorId is not null || primary.PrimaryContributorId is not null)
            {
                var linked = contributor.PrimaryContributorId is not null ? contributor : primary;
                throw new InvalidContributorChangeException($"{linked.Email} is already linked to another contributor.");
            }

            await MoveAsync(context, id, primaryId, cancellationToken);
        }, cancellationToken);

    /// <summary>Makes a linked identity the primary one. The current primary becomes linked to it.</summary>
    public Task MakePrimaryAsync(int id, CancellationToken cancellationToken = default) =>
        writer.WriteAsync(async context =>
        {
            var contributor = await GetAsync(context, id, cancellationToken);
            if (contributor.PrimaryContributorId is { } currentId)
            {
                var current = await GetAsync(context, currentId, cancellationToken);
                await SeparateAsync(context, id, cancellationToken);
                await MoveAsync(context, currentId, id, cancellationToken);
                await UpdateExcludedAsync(context, id, current.IsExcluded, cancellationToken);
            }
        }, cancellationToken);

    /// <summary>Makes a linked identity a separate contributor again, which is not excluded.</summary>
    public Task UnlinkAsync(int id, CancellationToken cancellationToken = default) =>
        writer.WriteAsync(context => SeparateAsync(context, id, cancellationToken), cancellationToken);

    /// <summary>Moves a primary contributor and its linked identities, so that links stay one level deep.</summary>
    private static Task MoveAsync(BaliseDbContext context, int fromId, int toId, CancellationToken cancellationToken) =>
        context.Contributors
            .Where(c => c.Id == fromId || c.PrimaryContributorId == fromId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.PrimaryContributorId, (int?)toId)
                .SetProperty(c => c.IsExcluded, false), cancellationToken);

    private static Task SeparateAsync(BaliseDbContext context, int id, CancellationToken cancellationToken) =>
        context.Contributors
            .Where(c => c.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.PrimaryContributorId, (int?)null)
                .SetProperty(c => c.IsExcluded, false), cancellationToken);

    private static Task UpdateExcludedAsync(
        BaliseDbContext context, int primaryId, bool isExcluded, CancellationToken cancellationToken) =>
        context.Contributors
            .Where(c => c.Id == primaryId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.IsExcluded, isExcluded), cancellationToken);

    private static async Task<Contributor> GetAsync(BaliseDbContext context, int id, CancellationToken cancellationToken) =>
        await context.Contributors.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken)
        ?? throw new InvalidContributorChangeException("This contributor no longer exists.");
}
