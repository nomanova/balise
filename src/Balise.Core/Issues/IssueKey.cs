using System.Text.RegularExpressions;

namespace Balise.Core.Issues;

/// <summary>Finds the keys of issues in text, such as "WEB-12" in "feature/web-12_search".</summary>
public static partial class IssueKey
{
    /// <summary>
    /// Returns the keys in capitals, without duplicates. Other text can look like a key, such as "UTF-8", so a key
    /// does not mean that the issue exists.
    /// </summary>
    public static IReadOnlyList<string> Find(string text) =>
        Pattern().Matches(text).Select(m => m.Value.ToUpperInvariant()).Distinct().ToList();

    [GeneratedRegex("(?<![A-Za-z0-9])[A-Za-z][A-Za-z0-9_]{1,30}-[1-9][0-9]{0,9}(?![A-Za-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
