using Balise.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Balise.Data.PullRequests;

/// <summary>Manages which accounts at git providers are bots, whose pull requests and reviews do not count.</summary>
public sealed class ProviderAccountService(IDbContextFactory<BaliseDbContext> contextFactory, DatabaseWriter writer)
{
    public async Task<List<ProviderAccount>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.ProviderAccounts.AsNoTracking()
            .Include(a => a.Contributor)
            .OrderByDescending(a => a.IsBot)
            .ThenBy(a => a.Name)
            .ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);
    }

    public Task SetBotAsync(int id, bool isBot, CancellationToken cancellationToken = default) =>
        writer.WriteAsync(context => context.ProviderAccounts
            .Where(a => a.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.IsBot, isBot), cancellationToken), cancellationToken);
}
