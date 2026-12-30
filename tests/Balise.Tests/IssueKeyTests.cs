using Balise.Core.Issues;

namespace Balise.Tests;

public class IssueKeyTests
{
    [Theory]
    [InlineData("WEB-12 Add search", "WEB-12")]
    [InlineData("bugfix/web-12_search", "WEB-12")]
    [InlineData("Feature/WEB-12: search (API2-3, WEB-12)", "WEB-12 API2-3")]
    [InlineData("Add search", "")]
    [InlineData("WEB-012, WEB-12a, 1WEB-12 and W-1", "")]
    public void Finds_keys_in_titles(string title, string expected) =>
        Assert.Equal(expected, string.Join(' ', IssueKey.Find(title)));
}
