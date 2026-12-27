using Balise.Core;
using Balise.Core.Entities;
using Balise.Core.Git;
using Microsoft.EntityFrameworkCore;

namespace Balise.Data.Repositories;

/// <summary>The input is invalid; the message can be shown to the user.</summary>
public class InvalidRepositoryException(string message) : Exception(message);

public sealed class RepositoryService(IDbContextFactory<BaliseDbContext> contextFactory, ITokenProtector tokenProtector)
{
    public async Task<List<TrackedRepository>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.Repositories.AsNoTracking().OrderBy(r => r.Name).ToListAsync(cancellationToken);
    }

    public async Task<TrackedRepository?> FindAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.Repositories.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    public async Task<TrackedRepository> AddAsync(
        string url, string? name, string? username, string? token, CancellationToken cancellationToken = default)
    {
        if (!RepositoryUrl.TryNormalize(url, out var normalizedUrl, out var error))
        {
            throw new InvalidRepositoryException(error);
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (await context.Repositories.AnyAsync(r => r.Url == normalizedUrl, cancellationToken))
        {
            throw new InvalidRepositoryException("This repository has already been added.");
        }

        var repository = new TrackedRepository
        {
            Name = Clean(name) ?? RepositoryUrl.SuggestName(normalizedUrl),
            Url = normalizedUrl,
            Username = Clean(username),
            ProtectedToken = Clean(token) is { } value ? tokenProtector.Protect(value) : null,
            CreatedAt = DateTime.UtcNow,
        };
        context.Repositories.Add(repository);
        await context.SaveChangesAsync(cancellationToken);
        return repository;
    }

    /// <param name="newToken">Replaces the stored token. When empty, the stored token is kept.</param>
    /// <param name="removeToken">Removes the stored token.</param>
    public async Task UpdateAsync(
        int id, string? name, string? username, string? newToken, bool removeToken,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var repository = await context.Repositories.FirstOrDefaultAsync(r => r.Id == id, cancellationToken)
            ?? throw new InvalidRepositoryException("This repository no longer exists.");

        repository.Name = Clean(name) ?? RepositoryUrl.SuggestName(repository.Url);
        repository.Username = Clean(username);
        if (removeToken)
        {
            repository.ProtectedToken = null;
        }
        else if (Clean(newToken) is { } value)
        {
            repository.ProtectedToken = tokenProtector.Protect(value);
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
