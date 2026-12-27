using Balise.Core;
using Balise.Core.Entities;
using Balise.Data;
using Balise.Web.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Balise.Tests.Support;

/// <summary>A migrated SQLite database on disk, with the services needed to use it.</summary>
public sealed class TestDatabase : IDbContextFactory<BaliseDbContext>
{
    private readonly DbContextOptions<BaliseDbContext> _options;

    public TestDatabase(TemporaryDirectory directory)
    {
        BaliseOptions = new BaliseOptions { DataDirectory = directory.Path, SyncInterval = TimeSpan.Zero };
        _options = new DbContextOptionsBuilder<BaliseDbContext>()
            .UseSqlite($"Data Source={BaliseOptions.DatabasePath};Pooling=False")
            .Options;
        Writer = new DatabaseWriter(this);
        using var context = CreateDbContext();
        context.Database.Migrate();
    }

    public BaliseOptions BaliseOptions { get; }

    public DatabaseWriter Writer { get; }

    public ITokenProtector TokenProtector { get; } = new DataProtectionTokenProtector(new EphemeralDataProtectionProvider());

    public BaliseDbContext CreateDbContext() => new(_options);

    public async Task<int> AddRepositoryAsync(string url, Action<TrackedRepository>? configure = null)
    {
        await using var context = CreateDbContext();
        var repository = new TrackedRepository { Name = url, Url = url, CreatedAt = DateTime.UtcNow };
        configure?.Invoke(repository);
        context.Repositories.Add(repository);
        await context.SaveChangesAsync();
        return repository.Id;
    }

    public async Task<TrackedRepository> GetRepositoryAsync(int id)
    {
        await using var context = CreateDbContext();
        return await context.Repositories.AsNoTracking().SingleAsync(r => r.Id == id);
    }

    public async Task<List<Commit>> GetCommitsAsync(int repositoryId)
    {
        await using var context = CreateDbContext();
        return await context.Commits.AsNoTracking().Include(c => c.Contributor)
            .Where(c => c.RepositoryId == repositoryId).ToListAsync();
    }
}
