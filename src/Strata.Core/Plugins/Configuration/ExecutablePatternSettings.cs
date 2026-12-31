using System.Text.RegularExpressions;

namespace CORE.Plugins.Configuration;

/// <summary>Validated filename evidence patterns. These patterns never authorize actions.</summary>
public sealed class ExecutablePatternSettings
{
    public Regex Utility { get; }
    public Regex Uninstaller { get; }
    public Regex UninstallerPrefix { get; }
    public Regex EmbeddedUninstall { get; }
    public Regex SeparatedUninstall { get; }
    public Regex BareUninstall { get; }
    public Regex Version { get; }
    public Regex ProductVersionSuffix { get; }
    public Regex Shipping { get; }
    public Regex Updater { get; }
    public Regex Auxiliary { get; }
    public Regex SourceMaintenance { get; }

    internal ExecutablePatternSettings(PluginSettings.ExecutablePatternDocument doc)
    {
        Utility = Parse(doc.Utility, nameof(Utility));
        Uninstaller = Parse(doc.Uninstaller, nameof(Uninstaller));
        UninstallerPrefix = Parse(doc.UninstallerPrefix, nameof(UninstallerPrefix));
        EmbeddedUninstall = Parse(doc.EmbeddedUninstall, nameof(EmbeddedUninstall));
        SeparatedUninstall = Parse(doc.SeparatedUninstall, nameof(SeparatedUninstall));
        BareUninstall = Parse(doc.BareUninstall, nameof(BareUninstall));
        Version = Parse(doc.Version, nameof(Version));
        ProductVersionSuffix = Parse(doc.ProductVersionSuffix, nameof(ProductVersionSuffix));
        Shipping = Parse(doc.Shipping, nameof(Shipping));
        Updater = Parse(doc.Updater, nameof(Updater));
        Auxiliary = Parse(doc.Auxiliary, nameof(Auxiliary));
        SourceMaintenance = Parse(doc.SourceMaintenance, nameof(SourceMaintenance));
    }

    private static Regex Parse(string? pattern, string name)
    {
        if (string.IsNullOrWhiteSpace(pattern) || pattern.Length > 256 || pattern.Any(char.IsControl))
            throw new InvalidDataException($"Invalid executable pattern: {name}.");
        try
        {
            var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant |
                RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));
            if (regex.IsMatch(string.Empty))
                throw new InvalidDataException($"Executable pattern matches an empty name: {name}.");
            return regex;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException($"Invalid executable pattern: {name}.", ex);
        }
    }
}
