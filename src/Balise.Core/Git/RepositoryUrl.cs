using System.Diagnostics.CodeAnalysis;

namespace Balise.Core.Git;

public static class RepositoryUrl
{
    /// <summary>Validates and normalises a clone URL. Only HTTPS URLs without embedded credentials are accepted.</summary>
    public static bool TryNormalize(
        string? input, [NotNullWhen(true)] out string? url, [NotNullWhen(false)] out string? error)
    {
        url = null;
        if (!Uri.TryCreate(input?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            error = "Enter an HTTPS clone URL, such as https://github.com/owner/repository.git.";
            return false;
        }

        if (uri.UserInfo.Length > 0)
        {
            error = "Remove the credentials from the URL and enter them in the username and token fields.";
            return false;
        }

        if (uri.AbsolutePath.Trim('/').Length == 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            error = "The URL does not point to a repository.";
            return false;
        }

        url = uri.AbsoluteUri.TrimEnd('/');
        error = null;
        return true;
    }

    /// <summary>Suggests a display name: the last path segment without ".git".</summary>
    public static string SuggestName(string url)
    {
        var name = Uri.UnescapeDataString(new Uri(url).Segments[^1].Trim('/'));
        return name.EndsWith(".git", StringComparison.OrdinalIgnoreCase) && name.Length > 4 ? name[..^4] : name;
    }
}
