using System.Diagnostics;

namespace CORE.Library;

/// <summary>Self-reported PE resource values. Never used to bind copies or break a ranking tie.</summary>
public sealed record ExecutableMetadata(string? Product, string? Company, string? OriginalFilename,
    string? FileVersion, string? ProductVersion)
{
    public static LaunchRecommendation ExplainWithVersions(DiscoveryEntry entry) =>
        ExplainWithVersions(entry, path =>
        {
            var relative = CatalogStore.ValidateExecutable(entry.Path, Path.GetRelativePath(entry.Path, path));
            var info = FileVersionInfo.GetVersionInfo(Path.Combine(entry.Path, relative));
            return new(info.ProductName, info.CompanyName, info.OriginalFilename, info.FileVersion, info.ProductVersion);
        });

    internal static LaunchRecommendation ExplainWithVersions(DiscoveryEntry entry, Func<string, ExecutableMetadata> read)
    {
        var result = LaunchRanking.Explain(entry);
        return result with
        {
            Alternatives = result.Alternatives.Select(option =>
            {
                string reason;
                try { reason = read(option.Path).Describe(entry.Name, option.Path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                    or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    reason = "PE version resource unavailable.";
                }
                return option with { Reasons = [.. option.Reasons, reason] };
            }).ToArray()
        };
    }

    private string Describe(string folder, string path)
    {
        var values = new List<string>();
        void Add(string name, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var safe = new string(value.Take(160).Select(c => char.IsControl(c) ? ' ' : c).ToArray());
            values.Add($"{name}={safe}");
        }
        Add("product", Product);
        Add("company", Company);
        Add("original", OriginalFilename);
        Add("file version", FileVersion);
        Add("product version", ProductVersion);
        if (values.Count == 0) return "No PE version fields observed.";
        if (!string.IsNullOrWhiteSpace(Product) && DiscoverySignals.Normalize(Product) is { Length: > 0 } name &&
            name == DiscoverySignals.Normalize(DiscoverySignals.ProductStem(folder)))
            values.Add("product matches folder");
        if (!string.IsNullOrWhiteSpace(OriginalFilename))
            values.Add(StringComparer.OrdinalIgnoreCase.Equals(OriginalFilename, Path.GetFileName(path))
                ? "original filename matches" : "original filename differs");
        return "PE version resource (unverified): " + string.Join(", ", values);
    }
}
