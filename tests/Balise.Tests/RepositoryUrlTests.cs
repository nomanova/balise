using Balise.Core.Git;

namespace Balise.Tests;

public class RepositoryUrlTests
{
    [Theory]
    [InlineData(" https://GitHub.com/owner/repo.git/ ", "https://github.com/owner/repo.git")]
    [InlineData("https://dev.azure.com/org/my%20project/_git/repo", "https://dev.azure.com/org/my%20project/_git/repo")]
    public void Accepts_https_urls(string input, string expected)
    {
        Assert.True(RepositoryUrl.TryNormalize(input, out var url, out _));
        Assert.Equal(expected, url);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("owner/repo")]
    [InlineData("/etc/passwd")]
    [InlineData("file:///srv/repo.git")]
    [InlineData("http://github.com/owner/repo.git")]
    [InlineData("git@github.com:owner/repo.git")]
    [InlineData("https://user:token@github.com/owner/repo.git")]
    [InlineData("https://github.com/")]
    [InlineData("https://github.com/owner/repo.git?token=x")]
    public void Rejects_other_urls(string? input)
    {
        Assert.False(RepositoryUrl.TryNormalize(input, out _, out var error));
        Assert.NotEmpty(error);
    }

    [Theory]
    [InlineData("https://github.com/owner/repo.git", "repo")]
    [InlineData("https://github.com/owner/my%20repo", "my repo")]
    public void Suggests_name(string url, string expected) => Assert.Equal(expected, RepositoryUrl.SuggestName(url));
}
