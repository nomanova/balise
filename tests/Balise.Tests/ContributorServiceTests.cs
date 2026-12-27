using Balise.Core.Entities;
using Balise.Data.Contributors;
using Balise.Tests.Support;

namespace Balise.Tests;

public sealed class ContributorServiceTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly TestDatabase _database;
    private readonly ContributorService _service;
    private readonly int _work;
    private readonly int _home;
    private readonly int _old;
    private readonly int _bob;

    public ContributorServiceTests()
    {
        _database = new TestDatabase(_directory);
        _service = new ContributorService(_database, _database.Writer);
        _bob = Add("Bob", "bob@example.com");
        _work = Add("Ada", "ada@work.example");
        _home = Add("ada", "ada@home.example");
        _old = Add("Zoe", "ada@old.example");
    }

    [Fact]
    public async Task Linking_brings_along_identities_already_linked()
    {
        await _service.LinkAsync(_old, _home);
        await _service.LinkAsync(_home, _work);

        await AssertPrimaryAsync(_work, _home, _old);
    }

    [Fact]
    public async Task Making_an_identity_primary_moves_the_whole_group()
    {
        await _service.LinkAsync(_home, _work);
        await _service.LinkAsync(_old, _work);

        await _service.MakePrimaryAsync(_home);

        await AssertPrimaryAsync(_home, _old, _work);
    }

    [Fact]
    public async Task Making_a_primary_identity_primary_changes_nothing()
    {
        await _service.LinkAsync(_home, _work);

        await _service.MakePrimaryAsync(_work);

        await AssertPrimaryAsync(_work, _home);
    }

    [Fact]
    public async Task Unlinking_leaves_the_other_links_intact()
    {
        await _service.LinkAsync(_home, _work);
        await _service.LinkAsync(_old, _work);

        await _service.UnlinkAsync(_home);

        await AssertPrimaryAsync(_work, _old);
        await AssertPrimaryAsync(_home);
    }

    [Fact]
    public async Task Rejects_links_that_are_not_between_two_primary_contributors()
    {
        await _service.LinkAsync(_home, _work);

        await AssertRejectedAsync(_work, _work);
        await AssertRejectedAsync(_home, _bob);
        await AssertRejectedAsync(_bob, _home);
        await AssertRejectedAsync(_work, _home);
        await AssertRejectedAsync(999, _work);
        await AssertRejectedAsync(_bob, 999);
        await AssertPrimaryAsync(_work, _home);
        await AssertPrimaryAsync(_bob);
    }

    [Fact]
    public async Task Lists_primary_contributors_with_the_same_name_first()
    {
        await _service.LinkAsync(_old, _bob);
        var work = (await _service.FindAsync(_work))!.Primary;

        Assert.Equal([_home, _bob], (await _service.ListLinkableAsync(work)).Select(c => c.Id));
    }

    [Fact]
    public async Task Excluding_any_identity_excludes_the_person()
    {
        await _service.LinkAsync(_home, _work);

        await _service.SetExcludedAsync(_home, true);
        await AssertExcludedAsync(_work);

        await _service.SetExcludedAsync(_home, false);
        await AssertExcludedAsync();
    }

    [Fact]
    public async Task Exclusion_moves_to_a_new_primary_identity()
    {
        await _service.LinkAsync(_home, _work);
        await _service.SetExcludedAsync(_work, true);

        await _service.MakePrimaryAsync(_home);
        await AssertExcludedAsync(_home);

        await _service.UnlinkAsync(_work);
        await AssertExcludedAsync(_home);
    }

    [Fact]
    public async Task Linked_identity_follows_its_primary_and_forgets_its_own_exclusion()
    {
        await _service.SetExcludedAsync(_home, true);

        await _service.LinkAsync(_home, _work);
        await AssertExcludedAsync();

        await _service.UnlinkAsync(_home);
        await AssertExcludedAsync();
    }

    [Fact]
    public async Task Finds_nothing_for_an_unknown_contributor() => Assert.Null(await _service.FindAsync(999));

    public void Dispose() => _directory.Dispose();

    private int Add(string name, string email)
    {
        using var context = _database.CreateDbContext();
        var contributor = new Contributor { Name = name, Email = email };
        context.Contributors.Add(contributor);
        context.SaveChanges();
        return contributor.Id;
    }

    private Task AssertRejectedAsync(int id, int primaryId) =>
        Assert.ThrowsAsync<InvalidContributorChangeException>(() => _service.LinkAsync(id, primaryId));

    private async Task AssertExcludedAsync(params int[] ids) =>
        Assert.Equal(ids, (await _service.ListExcludedAsync()).Select(c => c.Id));

    /// <summary>Checks that each identity leads to the same primary and linked identities.</summary>
    private async Task AssertPrimaryAsync(int primaryId, params int[] linkedIds)
    {
        foreach (var id in linkedIds.Prepend(primaryId))
        {
            var identities = await _service.FindAsync(id);
            Assert.NotNull(identities);
            Assert.Equal(primaryId, identities.Primary.Id);
            Assert.Equal(linkedIds.Order(), identities.Linked.Select(c => c.Id).Order());
        }
    }
}
