#:property PublishAot=false
using System.Text.RegularExpressions;

var errors = 0;
var entries = new Dictionary<string, string>();
var profile = new Regex(@"(?:[A-Za-z]:[\\/]+Users|(?<![\w./])/(?:Users|home))[\\/]+[\w.-]", RegexOptions.IgnoreCase);
var link = new Regex("""\[[^\]]*\]\(\s*(?:<(?<path>[^>]+)>|(?<path>(?:[^\s()]|\([^()]*\))+))(?:\s+["'][^"']*["'])?\s*\)""");
var root = Directory.GetCurrentDirectory();

Check("AGENTS.md");
Check("README.md");
Check("tests/README.md");
foreach (var folder in new[] { "docs", ".agents/memory", ".agents/state", ".agents/skills" })
    if (Directory.Exists(folder))
        Visit(folder);

Console.WriteLine($"Documentation check finished with {errors} error(s).");
return errors == 0 ? 0 : 1;

void Error(string file, int line, string message)
{
    Console.Error.WriteLine($"{file}:{line}: {message}");
    errors++;
}

void Visit(string folder)
{
    foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos().OrderBy(i => i.Name))
    {
        if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
            continue;
        var path = $"{folder}/{item.Name}";
        if (item is DirectoryInfo directory)
        {
            if (path.Equals("docs/archive", StringComparison.OrdinalIgnoreCase) ||
                item.Name.Equals("reports", StringComparison.OrdinalIgnoreCase))
                continue;
            if (folder == ".agents/skills" && !directory.EnumerateFiles().Any(f => f.Name == "SKILL.md"))
                Error($"{path}/SKILL.md", 1, "Expected a file named SKILL.md.");
            Visit(path);
        }
        else if (item.Extension.Equals(".md", StringComparison.OrdinalIgnoreCase))
            Check(path);
    }
}

void Check(string file)
{
    if (!File.Exists(file))
    {
        Error(file, 1, "Missing guide. Run from the repository root.");
        return;
    }
    var lines = File.ReadAllLines(file);
    var skill = Path.GetFileName(file) == "SKILL.md";
    var reference = file.StartsWith(".agents/skills/", StringComparison.Ordinal) &&
        file.Contains("/references/", StringComparison.Ordinal);
    var limit = file == "AGENTS.md" ? 120 : skill ? 150 : reference ? 200 : int.MaxValue;
    if (lines.Length > limit)
        Error(file, limit + 1, $"Exceeds the {limit}-line limit.");
    if (skill)
        CheckHeader(file, lines);

    string fence = "";
    for (var i = 0; i < lines.Length; i++)
    {
        var text = lines[i].Trim();
        if (profile.IsMatch(text))
            Error(file, i + 1, "Replace the personal profile path with a portable example.");
        if (fence.Length > 0)
        {
            if (text.StartsWith(fence, StringComparison.Ordinal) && text.TrimEnd(fence[0]).Length == 0)
                fence = "";
            continue;
        }
        fence = Regex.Match(text, @"^(?:`{3,}|~{3,})").Value;
        if (fence.Length > 0)
            continue;

        var id = Regex.Match(text, @"^##\s+([DP][0-9]+)\b").Groups[1].Value;
        if (id.Length > 0 && !entries.TryAdd(id, $"{file}:{i + 1}"))
            Error(file, i + 1, $"Duplicate {id}, first used at {entries[id]}.");
        foreach (Match match in link.Matches(Regex.Replace(text, "`[^`]*`", "")))
            CheckLink(file, i + 1, match.Groups["path"].Value);
    }
}

void CheckLink(string file, int line, string destination)
{
    var path = destination.Split('#', '?')[0];
    if (path.Length == 0 || Regex.IsMatch(path, @"^(?:[a-zA-Z][\w+.-]*:|//)"))
        return;
    path = Uri.UnescapeDataString(path).Replace('\\', '/');
    var folder = path.StartsWith('/') ? root : Path.GetDirectoryName(Path.GetFullPath(file))!;
    if (!path.Contains('\0'))
    {
        var target = Path.GetFullPath(path.TrimStart('/'), folder);
        var relative = Path.GetRelativePath(root, target);
        if (!Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
            (File.Exists(target) || Directory.Exists(target)))
            return;
    }
    Error(file, line, $"Local link does not resolve inside the repository: {destination}");
}

void CheckHeader(string file, string[] lines)
{
    var end = lines.FirstOrDefault() == "---" ? Array.IndexOf(lines, "---", 1) : -1;
    if (end < 0)
    {
        Error(file, 1, "Expected front matter between --- lines.");
        return;
    }
    var folder = Path.GetFileName(Path.GetDirectoryName(file))!;
    foreach (var key in new[] { "name", "description" })
    {
        var fields = Enumerable.Range(1, end - 1)
            .Where(i => lines[i].StartsWith(key + ":", StringComparison.Ordinal)).ToArray();
        if (fields.Length != 1)
        {
            Error(file, fields.Length == 0 ? 1 : fields[1] + 1, $"Expected exactly one {key} field.");
            continue;
        }
        var index = fields[0];
        var value = lines[index][(key.Length + 1)..].Trim().Trim('"', '\'').Trim();
        if (value.Length == 0 || value.StartsWith('#') || value is ">" or "|")
            Error(file, index + 1, $"Expected a one-line {key} value.");
        else if (key == "name" && (value != folder || value.Length > 64 ||
                 !Regex.IsMatch(value, "^[a-z0-9]+(-[a-z0-9]+)*$")))
            Error(file, index + 1, $"Use the lowercase skill directory name '{folder}' as the name.");
    }
}
