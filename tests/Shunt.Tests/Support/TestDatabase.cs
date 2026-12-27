using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Shunt.Core;
using Shunt.Core.Entities;
using Shunt.Data;
using Shunt.Web.Security;

namespace Shunt.Tests.Support;

/// <summary>A migrated SQLite database on disk, with the services needed to use it.</summary>
public sealed class TestDatabase : IDbContextFactory<ShuntDbContext>
{
    private readonly DbContextOptions<ShuntDbContext> _options;

    public TestDatabase(TemporaryDirectory directory)
    {
        ShuntOptions = new ShuntOptions { DataDirectory = directory.Path, SyncInterval = TimeSpan.Zero };
        _options = new DbContextOptionsBuilder<ShuntDbContext>()
            .UseSqlite($"Data Source={ShuntOptions.DatabasePath};Pooling=False")
            .Options;
        Writer = new DatabaseWriter(this);
        using var context = CreateDbContext();
        context.Database.Migrate();
    }

    public ShuntOptions ShuntOptions { get; }

    public DatabaseWriter Writer { get; }

    public ITokenProtector TokenProtector { get; } = new DataProtectionTokenProtector(new EphemeralDataProtectionProvider());

    public ShuntDbContext CreateDbContext() => new(_options);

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
