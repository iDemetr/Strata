using System.Text.RegularExpressions;

namespace RecognitionReport;

internal static class Topology
{
    private static readonly HashSet<string> Personal = new(StringComparer.OrdinalIgnoreCase)
    {
        "Users", "Documents", "Desktop", "Downloads", "Pictures", "Videos", "Music",
        "AppData", "OneDrive", "Contacts", "Favorites", "Recent", "Saved Games"
    };
    private static readonly HashSet<string> SystemNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "System32", "SysWOW64", "Common Files", "WindowsApps", "System", "Shared"
    };
    private static readonly Regex Utility = new(
        @"(?:setup|unins(?:tall(?:er)?)?\d*|uninstall\d*|install(?:er)?|updat(?:e|er)|patcher|crashreporter|crashhandler)(?:[._ 0-9-]*(?:x86|x64|arm64)?\.exe)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Version = new(@"^v?\d+(?:[._-]\d+){1,4}$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Maintenance = new(@"(?:setup|install|unins|updat|cache|temp|logs?|repair)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    internal static TopologyRow[] Collect(ReportRoot[] roots, Dictionary<string, string> statuses, List<ReportIssue> issues)
    {
        var rows = new List<TopologyRow>();
        foreach (var root in roots)
        {
            try
            {
                if ((File.GetAttributes(root.Path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Root is a reparse point.");
                Visit(root.Path, root.Path, 1);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                issues.Add(new(root.Path, ex.Message));
            }
        }
        return rows.ToArray();

        void Visit(string root, string parent, int depth)
        {
            FileSystemInfo[] children;
            try { children = new DirectoryInfo(parent).EnumerateFileSystemInfos().ToArray(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                issues.Add(new(parent, ex.Message));
                return;
            }
            var folders = children.OfType<DirectoryInfo>().ToArray();
            foreach (var folder in folders)
            {
                string? excluded = null, issue = null;
                FileSystemInfo[] contents = [];
                try
                {
                    if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) excluded = "reparse";
                    else if (Personal.Contains(folder.Name)) excluded = "personal";
                    else contents = folder.EnumerateFileSystemInfos().Where(f =>
                        (f.Attributes & FileAttributes.ReparsePoint) == 0).ToArray();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    excluded = "access";
                    issue = ex.Message;
                    issues.Add(new(folder.FullName, ex.Message));
                }
                var files = contents.OfType<FileInfo>().ToArray();
                var dirs = contents.OfType<DirectoryInfo>().ToArray();
                var exe = files.Where(f => f.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)).ToArray();
                var utilities = exe.Count(f => Utility.IsMatch(f.Name));
                var matched = exe.Count(f => !Utility.IsMatch(f.Name) &&
                    Normalize(Path.GetFileNameWithoutExtension(f.Name)) == Normalize(folder.Name));
                var hasGame = files.Any(f => new[] { "UnityPlayer.dll", "GameAssembly.dll", "steam_api.dll", "steam_api64.dll" }
                    .Contains(f.Name, StringComparer.OrdinalIgnoreCase) ||
                    f.Name.EndsWith("-Shipping.exe", StringComparison.OrdinalIgnoreCase));
                statuses.TryGetValue(folder.FullName, out var status);
                var state = status?.Split('|');
                rows.Add(new(root, folder.FullName, Path.GetRelativePath(root, folder.FullName), depth,
                    exe.Length, files.Count(f => f.Extension.Equals(".dll", StringComparison.OrdinalIgnoreCase)),
                    files.Length - exe.Length - files.Count(f => f.Extension.Equals(".dll", StringComparison.OrdinalIgnoreCase)),
                    utilities, matched, exe.Length - utilities,
                    dirs.Any(d => d.Name.Equals("bin", StringComparison.OrdinalIgnoreCase)),
                    dirs.Any(d => new[] { "x64", "x86", "arm64" }.Contains(d.Name, StringComparer.OrdinalIgnoreCase)),
                    exe.Any(f => f.Name.StartsWith("unins", StringComparison.OrdinalIgnoreCase)), hasGame, excluded,
                    folders.Length, Version.IsMatch(folder.Name), Guid.TryParse(folder.Name.Trim('{', '}'), out _),
                    SystemNames.Contains(folder.Name), Maintenance.IsMatch(folder.Name),
                    Normalize(folder.Name) == Normalize(new DirectoryInfo(parent).Name),
                    state?.ElementAtOrDefault(0), state?.ElementAtOrDefault(1) == "true", issue));
                if (excluded == null && depth < 3) Visit(root, folder.FullName, depth + 1);
            }
        }
    }

    private static string Normalize(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
}