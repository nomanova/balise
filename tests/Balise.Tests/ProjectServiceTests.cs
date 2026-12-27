using Balise.Data.Projects;
using Balise.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace Balise.Tests;

public sealed class ProjectServiceTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly TestDatabase _database;
    private readonly ProjectService _service;

    public ProjectServiceTests()
    {
        _database = new TestDatabase(_directory);
        _service = new ProjectService(_database, _database.Writer);
    }

    [Fact]
    public async Task Names_are_trimmed_required_and_unique_regardless_of_case()
    {
        var shop = await _service.AddAsync(" Shop ", []);
        var other = await _service.AddAsync("Other", []);

        await Assert.ThrowsAsync<InvalidProjectException>(() => _service.AddAsync(" ", []));
        await Assert.ThrowsAsync<InvalidProjectException>(() => _service.AddAsync("shop", []));
        await Assert.ThrowsAsync<InvalidProjectException>(() => _service.UpdateAsync(other, "SHOP", []));
        await _service.UpdateAsync(shop, "SHOP", []);

        Assert.Equal(["Other", "SHOP"], (await _service.ListAsync()).Select(p => p.Name));
    }

    [Fact]
    public async Task Update_replaces_the_repositories_and_skips_missing_ones()
    {
        var web = await _database.AddRepositoryAsync("web");
        var api = await _database.AddRepositoryAsync("api");
        var docs = await _database.AddRepositoryAsync("docs");
        var id = await _service.AddAsync("Shop", [web, api]);
        await _service.AddAsync("Website", [web]);

        await _service.UpdateAsync(id, "Shop", [web, docs, 999]);

        var projects = await _service.ListAsync();
        Assert.Equal(["docs", "web"], projects[0].Repositories.Select(r => r.Name));
        Assert.Equal(["web"], projects[1].Repositories.Select(r => r.Name));
    }

    [Fact]
    public async Task Updating_a_deleted_project_gives_a_clear_error() =>
        await Assert.ThrowsAsync<InvalidProjectException>(() => _service.UpdateAsync(999, "Shop", []));

    [Fact]
    public async Task Deleting_a_project_keeps_its_repositories()
    {
        var web = await _database.AddRepositoryAsync("web");
        var id = await _service.AddAsync("Shop", [web]);

        await _service.DeleteAsync(id);

        Assert.Empty(await _service.ListAsync());
        Assert.Equal("web", (await _database.GetRepositoryAsync(web)).Name);
    }

    [Fact]
    public async Task Deleting_a_repository_keeps_its_projects()
    {
        var web = await _database.AddRepositoryAsync("web");
        await _service.AddAsync("Shop", [web]);

        await using (var context = _database.CreateDbContext())
        {
            await context.Repositories.Where(r => r.Id == web).ExecuteDeleteAsync();
        }

        Assert.Empty(Assert.Single(await _service.ListAsync()).Repositories);
    }

    public void Dispose() => _directory.Dispose();
}
