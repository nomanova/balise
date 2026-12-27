using Microsoft.Extensions.FileSystemGlobbing;

namespace Balise.Core.Git;

/// <summary>Decides which files count towards lines added and removed.</summary>
public sealed class LineCountFilter
{
    private readonly Matcher _excluded = new(StringComparison.OrdinalIgnoreCase);

    public LineCountFilter(IEnumerable<string> excludedPatterns)
    {
        _excluded.AddIncludePatterns(excludedPatterns);
    }

    public bool Counts(string path) => !_excluded.Match(path).HasMatches;
}
