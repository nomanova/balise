using Microsoft.EntityFrameworkCore;

namespace Balise.Data;

/// <summary>
/// Runs writes one at a time, each in its own transaction. SQLite has a single writer, so taking turns avoids
/// lock timeouts, and it keeps two writers from acting on the same outdated state.
/// </summary>
public sealed class DatabaseWriter(IDbContextFactory<BaliseDbContext> contextFactory)
{
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public async Task WriteAsync(Func<BaliseDbContext, Task> write, CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await write(context);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
