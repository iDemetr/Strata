namespace CORE.Library;

/// <summary>A name associated with an installation. Inferred names are hints only.</summary>
public sealed record AliasMatch(Guid InstallationId, string Text, string Source, bool Inferred);

internal static class AliasSearch
{
    internal static AliasMatch[] ForEntry(CatalogEntry entry)
    {
        var matches = entry.Aliases
            .Where(a => a != null && !string.IsNullOrWhiteSpace(a.Text) && !string.IsNullOrWhiteSpace(a.Source))
            .Select(a => new AliasMatch(entry.Id, a.Text, a.Source, false))
            .ToList();
        var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(entry.Path));
        if (!string.IsNullOrWhiteSpace(folderName))
            matches.Add(new(entry.Id, folderName, "Installation folder name", true));
        return matches.Distinct().ToArray();
    }

    internal static AliasMatch[] Ordered(IEnumerable<AliasMatch> matches) => matches
        .OrderBy(m => m.Inferred)
        .ThenBy(m => m.Text, StringComparer.OrdinalIgnoreCase)
        .ThenBy(m => m.InstallationId)
        .ThenBy(m => m.Source, StringComparer.Ordinal)
        .ToArray();
}
