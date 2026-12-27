using Balise.Core.Git;

namespace Balise.Tests;

public class MailmapTests
{
    [Theory]
    [InlineData("Ada Lovelace <old@x.org>", "Ada Lovelace", "old@x.org")]
    [InlineData("<ada@x.org> <old@x.org>", "ada", "ada@x.org")]
    [InlineData("Ada Lovelace <ada@x.org> <OLD@x.org>", "Ada Lovelace", "ada@x.org")]
    [InlineData("Ada Lovelace <ada@x.org> ADA <old@x.org> # comment", "Ada Lovelace", "ada@x.org")]
    [InlineData("Ada Lovelace <ada@x.org> someone else <old@x.org>", "ada", "old@x.org")]
    [InlineData("# Ada Lovelace <ada@x.org> <old@x.org>", "ada", "old@x.org")]
    [InlineData("not a mapping", "ada", "old@x.org")]
    [InlineData(null, "ada", "old@x.org")]
    public void Resolves_author(string? mailmap, string expectedName, string expectedEmail)
    {
        Assert.Equal((expectedName, expectedEmail), Mailmap.Parse(mailmap).Resolve("ada", "old@x.org"));
    }

    [Fact]
    public void Entry_with_a_name_wins_over_entry_with_only_an_email()
    {
        var mailmap = Mailmap.Parse("Shared <shared@x.org> <pc@x.org>\r\nBob <bob@x.org> bob <pc@x.org>\r\n");

        Assert.Equal(("Bob", "bob@x.org"), mailmap.Resolve("bob", "pc@x.org"));
        Assert.Equal(("Shared", "shared@x.org"), mailmap.Resolve("carol", "pc@x.org"));
    }
}
