using Balise.Core.Git;
using Balise.Data.Repositories;
using Balise.Tests.Support;

namespace Balise.Tests;

public sealed class RepositoryServiceTests : IDisposable
{
    private const string Url = "https://example.com/owner/repo.git";

    private readonly TemporaryDirectory _directory = new();
    private readonly TestDatabase _database;
    private readonly RepositoryService _service;

    public RepositoryServiceTests()
    {
        _database = new TestDatabase(_directory);
        _service = new RepositoryService(_database, _database.TokenProtector);
    }

    [Fact]
    public async Task Stores_the_token_encrypted()
    {
        var id = (await _service.AddAsync(Url, null, null, "secret")).Id;

        var repository = await _database.GetRepositoryAsync(id);
        Assert.Equal("repo", repository.Name);
        Assert.DoesNotContain("secret", repository.ProtectedToken);
        Assert.Equal("secret", _database.TokenProtector.Unprotect(repository.ProtectedToken!));
    }

    [Fact]
    public async Task Rejects_invalid_and_duplicate_urls()
    {
        await _service.AddAsync(Url, null, null, null);

        await Assert.ThrowsAsync<InvalidRepositoryException>(() => _service.AddAsync(Url, "Other", null, null));
        await Assert.ThrowsAsync<InvalidRepositoryException>(() => _service.AddAsync("/srv/repo", null, null, null));
    }

    [Fact]
    public async Task Keeps_replaces_or_removes_the_token_on_update()
    {
        var id = (await _service.AddAsync(Url, null, null, "first")).Id;

        await _service.UpdateAsync(id, "Renamed", null, newToken: "", removeToken: false);
        Assert.Equal("first", await GetTokenAsync(id));

        await _service.UpdateAsync(id, "Renamed", null, newToken: "second", removeToken: false);
        Assert.Equal("second", await GetTokenAsync(id));

        await _service.UpdateAsync(id, "Renamed", null, newToken: null, removeToken: true);
        Assert.Null(await GetTokenAsync(id));
    }

    [Fact]
    public void Token_that_cannot_be_decrypted_gives_a_clear_error() =>
        Assert.Throws<GitException>(() => _database.TokenProtector.Unprotect("invalid"));

    public void Dispose() => _directory.Dispose();

    private async Task<string?> GetTokenAsync(int id) =>
        (await _database.GetRepositoryAsync(id)).ProtectedToken is { } token
            ? _database.TokenProtector.Unprotect(token)
            : null;
}
