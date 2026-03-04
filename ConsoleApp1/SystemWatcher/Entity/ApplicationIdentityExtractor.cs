using System.Text.RegularExpressions;

namespace ConsoleApp1.SystemWatcher.Entities;

internal static class ApplicationIdentityExtractor
{
    static readonly Regex VersionRegex =
        new(@"(\d+\.\d+(\.\d+)*)",
            RegexOptions.Compiled);

    public static string NormalizeAppName(string folderName)
    {
        var cleaned = Regex.Replace(folderName, @"[\d\.\-_]+", "");
        return cleaned.Trim().ToLowerInvariant();
    }

    public static string? ExtractVersion(IEnumerable<string> entries)
    {
        foreach (var e in entries)
        {
            var match = VersionRegex.Match(e);
            if (match.Success)
                return match.Value;
        }

        return null;
    }

    public static string? ExtractVendor(string path)
    {
        var segments = path.Split(
            Path.DirectorySeparatorChar,
            StringSplitOptions.RemoveEmptyEntries);

        if (segments.Length < 2)
            return null;

        // heuristic: Program Files\Vendor\App
        if (segments[^3].Contains("program files",
            StringComparison.OrdinalIgnoreCase))
            return segments[^2];

        return null;
    }
}