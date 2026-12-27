using System.Text.RegularExpressions;

namespace Balise.Core.Git;

/// <summary>
/// Maps author names and emails to their canonical form, following git's .mailmap format:
/// <c>Proper Name &lt;proper@email&gt; Commit Name &lt;commit@email&gt;</c>, where the proper name,
/// the proper email and the commit name are optional.
/// </summary>
public sealed partial class Mailmap
{
    public static readonly Mailmap Empty = new();

    private readonly Dictionary<(string? Name, string Email), (string? Name, string? Email)> _entries = [];

    private Mailmap()
    {
    }

    public static Mailmap Parse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return Empty;
        }

        var mailmap = new Mailmap();
        foreach (var line in content.Split('\n'))
        {
            var match = LinePattern().Match(line);
            if (!match.Success)
            {
                continue;
            }

            var properName = NullIfEmpty(match.Groups["name1"].Value);
            var firstEmail = match.Groups["email1"].Value.Trim();
            var hasSecondEmail = match.Groups["email2"].Success;

            // With a single email it is the commit email, and only the name is replaced.
            var commitEmail = hasSecondEmail ? match.Groups["email2"].Value.Trim() : firstEmail;
            var properEmail = hasSecondEmail ? NullIfEmpty(firstEmail) : null;
            var commitName = hasSecondEmail ? NullIfEmpty(match.Groups["name2"].Value) : null;

            var key = Key(commitName, commitEmail);
            var existing = mailmap._entries.GetValueOrDefault(key);
            mailmap._entries[key] = (properName ?? existing.Name, properEmail ?? existing.Email);
        }

        return mailmap;
    }

    public (string Name, string Email) Resolve(string name, string email)
    {
        // An entry for this exact name and email wins over one for the email alone.
        if (_entries.TryGetValue(Key(name, email), out var entry) || _entries.TryGetValue(Key(null, email), out entry))
        {
            return (entry.Name ?? name, entry.Email ?? email);
        }

        return (name, email);
    }

    private static (string?, string) Key(string? name, string email) =>
        (name?.Trim().ToLowerInvariant(), email.Trim().ToLowerInvariant());

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex(@"^\s*(?<name1>[^<#][^<]*)?<(?<email1>[^>]*)>(?:(?<name2>[^<#]*)<(?<email2>[^>]*)>)?")]
    private static partial Regex LinePattern();
}
