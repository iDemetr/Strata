using System.Diagnostics;
using CORE.Plugins.Configuration;

namespace CORE.Library;

/// <summary>Self-reported PE resource values. Never used to bind copies or break a positive-score tie.</summary>
public sealed record ExecutableMetadata(string? Product, string? Company, string? OriginalFilename,
    string? FileVersion, string? ProductVersion)
{
    internal const int MaxFieldLength = 160;

    internal static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var chars = value.Take(MaxFieldLength).Select(c => char.IsControl(c) ||
            char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format ? ' ' : c).ToArray();
        var cleaned = new string(chars).Trim();
        if (cleaned.Length > 0 && char.IsHighSurrogate(cleaned[^1])) cleaned = cleaned[..^1].TrimEnd();
        return cleaned.Length == 0 ? null : cleaned;
    }

    internal static ExecutableMetadata Read(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return new(Clean(info.ProductName), Clean(info.CompanyName), Clean(info.OriginalFilename),
            Clean(info.FileVersion), Clean(info.ProductVersion));
    }

    internal bool IsEmpty => Product == null && Company == null && OriginalFilename == null &&
        FileVersion == null && ProductVersion == null;

    internal bool IsValid => !IsEmpty && new[] { Product, Company, OriginalFilename, FileVersion, ProductVersion }
        .All(value => value == null || value == Clean(value));

    private ExecutableMetadata Sanitized() => new(Clean(Product), Clean(Company), Clean(OriginalFilename),
        Clean(FileVersion), Clean(ProductVersion));

    public static LaunchRecommendation ExplainWithVersions(DiscoveryEntry entry) =>
        ExplainWithVersions(entry, path =>
        {
            var relative = CatalogStore.ValidateExecutable(entry.Path, Path.GetRelativePath(entry.Path, path));
            return Read(Path.Combine(entry.Path, relative));
        });

    internal static LaunchRecommendation ExplainWithVersions(DiscoveryEntry entry, Func<string, ExecutableMetadata> read)
    {
        var result = LaunchRanking.Explain(entry);
        var metadata = new Dictionary<string, ExecutableMetadata>(StringComparer.OrdinalIgnoreCase);
        var explained = result with
        {
            Alternatives = result.Alternatives.Select(option =>
            {
                string reason;
                try
                {
                    var pe = read(option.Path).Sanitized();
                    if (pe.IsValid) metadata[option.Path] = pe;
                    reason = pe.Describe(entry.Name, option.Path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                    or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    reason = "PE version resource unavailable.";
                }
                return option with { Reasons = [.. option.Reasons, reason] };
            }).ToArray()
        };
        return PeLaunchRanking.Apply(entry, explained, metadata);
    }

    internal string Describe(string folder, string path, PluginSettings? settings = null)
    {
        var values = new List<string>();
        void Add(string name, string? value)
        {
            var safe = Clean(value);
            if (safe == null) return;
            values.Add($"{name}={safe}");
        }
        Add("product", Product);
        Add("company", Company);
        Add("original", OriginalFilename);
        Add("file version", FileVersion);
        Add("product version", ProductVersion);
        if (values.Count == 0) return "No PE version fields observed.";
        if (!string.IsNullOrWhiteSpace(Product) && DiscoverySignals.Normalize(Product) is { Length: > 0 } name &&
            name == DiscoverySignals.Normalize(DiscoverySignals.ProductStem(folder, settings ?? PluginSettings.Current)))
            values.Add("product matches folder");
        if (!string.IsNullOrWhiteSpace(OriginalFilename))
            values.Add(StringComparer.OrdinalIgnoreCase.Equals(OriginalFilename, Path.GetFileName(path))
                ? "original filename matches" : "original filename differs literally");
        return "PE version resource (unverified): " + string.Join(", ", values);
    }
}
