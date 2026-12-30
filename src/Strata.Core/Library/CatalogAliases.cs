namespace CORE.Library;

/// <summary>An explicitly associated name and its recorded source for one catalog copy.</summary>
public sealed record CatalogAlias(string Text, string Source);

internal static class CatalogAliases
{
    private static bool ValidPart(string? value) => !string.IsNullOrWhiteSpace(value) &&
        value == value.Trim() && !value.Any(char.IsControl);

    private static bool Same(CatalogAlias left, CatalogAlias right) =>
        string.Equals(left.Text, right.Text, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.Source, right.Source, StringComparison.Ordinal);

    internal static bool Valid(CatalogAlias[]? aliases)
    {
        if (aliases == null) return false;
        var sources = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var alias in aliases)
        {
            if (alias == null || !ValidPart(alias.Text) || !ValidPart(alias.Source)) return false;
            if (!sources.TryGetValue(alias.Source, out var names))
                sources.Add(alias.Source, names = new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            if (!names.Add(alias.Text)) return false;
        }
        return true;
    }

    internal static CatalogEntry Change(CatalogEntry entry, string text, string source, bool add)
    {
        if (text == null || source == null || text.Any(char.IsControl) || source.Any(char.IsControl))
            throw new ArgumentException("Alias text and source are required and cannot contain control characters.");
        var alias = new CatalogAlias(text.Trim(), source.Trim());
        if (!ValidPart(alias.Text) || !ValidPart(alias.Source))
            throw new ArgumentException("Alias text and source must be nonempty and contain no control characters.");
        var exists = entry.Aliases.Any(a => Same(a, alias));
        if (add && exists) throw new InvalidOperationException("This alias and source are already registered.");
        if (!add && !exists) throw new ArgumentException("Select a registered alias and source.");
        return entry with
        {
            Aliases = add ? [.. entry.Aliases, alias] : entry.Aliases.Where(a => !Same(a, alias)).ToArray()
        };
    }
}

public static partial class CatalogStore
{
    public static CatalogEntry AddAlias(string path, Guid id, string text, string source) =>
        UpdateChoices(path, id, entry => CatalogAliases.Change(entry, text, source, true));

    public static CatalogEntry RemoveAlias(string path, Guid id, string text, string source) =>
        UpdateChoices(path, id, entry => CatalogAliases.Change(entry, text, source, false));
}
