using System.Text.Json;
using CORE.Logic.Detectors.Interfaces;
using CORE.Logic.Detectors.Rules;

namespace CORE.Plugins.Configuration;

// Only these built-in node types can be constructed. References are bounded and
// checked for cycles before any rules are made available.
internal static class LegacyRuleCompiler
{
    internal static readonly string[] Required =
    [
        "HasBin", "HasBinary", "HasLib", "HasInstall", "HasUninstall", "HasUpdater", "HasExecution",
        "HasLicence", "HasData", "HasJunk", "HasConfig", "HasSave", "HasModes", "HasLocalization",
        "DetectorWindowsApp", "DetectorSteamGame", "DetectorEGSGame", "DetectorGame", "DetectorInstallDir",
        "DetectorPortableApp", "DetectorSingleApp", "DetectorSDK", "DetectorUpdater", "DetectorInstaller",
        "DetectorUninstaller", "DetectorJunk", "DetectorConfig", "DetectorSaves", "DetectorMods",
        "DetectorData", "DetectorExecutables", "DetectorBranch", "DetectorArch"
    ];

    internal static IReadOnlyDictionary<string, object> Compile(Dictionary<string, JsonElement> definitions)
    {
        if (definitions.Count != Required.Length || Required.Any(key => !definitions.ContainsKey(key)))
            throw new InvalidDataException("Missing or unknown legacy detector definitions.");
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in Required)
        {
            try
            {
                var value = Resolve(key, 0);
                if (key.StartsWith("Has", StringComparison.Ordinal) ? value is not RuleNodeBase : value is not EntityRules)
                    throw new InvalidDataException("Definition has the wrong type.");
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException)
            {
                throw new InvalidDataException($"Invalid legacy detector '{key}': {ex.Message}", ex);
            }
        }
        return result;

        object Resolve(string key, int depth)
        {
            if (result.TryGetValue(key, out var cached)) return cached;
            if (depth > 24 || !definitions.TryGetValue(key, out var node) || !visiting.Add(key))
                throw new InvalidDataException("Invalid legacy detector reference.");
            var value = Build(node, depth + 1);
            visiting.Remove(key);
            result.Add(key, value);
            return value;
        }

        object Build(JsonElement node, int depth)
        {
            if (depth > 24 || node.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Invalid legacy detector node at depth {depth} ({node.ValueKind}).");
            CheckProperties(node, "kind", "args", "weight", "threshold", "ref");
            if (node.TryGetProperty("ref", out var reference))
            {
                if (node.EnumerateObject().Count() != 1) throw new InvalidDataException("Invalid detector reference.");
                return Resolve(Text(reference), depth + 1);
            }
            if (!node.TryGetProperty("kind", out var kindValue) || !node.TryGetProperty("args", out var argsValue) ||
                argsValue.ValueKind != JsonValueKind.Array || argsValue.GetArrayLength() is 0 or > 64)
                throw new InvalidDataException("Invalid detector arguments.");
            var kind = Text(kindValue);
            var args = argsValue.EnumerateArray().ToArray();
            double weight = Number(node, "weight", 1, 0.01, 100);
            double threshold = Number(node, "threshold", 0.6, 0, 1);
            if (kind == "EntityRules")
            {
                if (args.Length < 4 || weight != 1) throw new InvalidDataException("Invalid entity rule.");
                var name = Text(args[0]);
                if (!args[1].TryGetProperty("ref", out var typeRef) ||
                    !Text(typeRef).StartsWith("TypeDetection.", StringComparison.Ordinal) ||
                    !Enum.TryParse<TypeDetection>(Text(typeRef)[14..], out var type) || !Enum.IsDefined(type) ||
                    !args[2].TryGetInt32(out int priority) || priority is < 0 or > 1000)
                    throw new InvalidDataException("Invalid entity type or priority.");
                return new EntityRules(name, type, priority, args.Skip(3).Select(a => Rule(a, depth + 1)).ToArray())
                    { Threshold = threshold };
            }
            if (node.TryGetProperty("threshold", out _)) throw new InvalidDataException("Unexpected rule threshold.");
            RuleNodeBase rule;
            if (kind is "RequireAnyRegex" or "RequireRegex" or "OptionalRegex")
            {
                var patterns = args.Select(Text).ToArray();
                foreach (var pattern in patterns) CheckPattern(pattern);
                rule = kind switch
                {
                    "RequireAnyRegex" => new RequireAnyRegex(patterns),
                    "RequireRegex" => new RequireRegex(patterns),
                    _ => new OptionalRegex(patterns)
                };
            }
            else if (kind is "RootRegex" or "PathRegex" or "RegexRule")
            {
                if (args.Length != 1) throw new InvalidDataException("Invalid regex arguments.");
                var pattern = Text(args[0]);
                CheckPattern(pattern);
                rule = kind switch
                {
                    "RootRegex" => new RootRegex(pattern),
                    "PathRegex" => new PathRegex(pattern),
                    _ => new RegexRule(pattern)
                };
            }
            else if (kind == "HasExtensionRule")
            {
                if (args.Length is < 1 or > 2) throw new InvalidDataException("Invalid extension rule.");
                int count = 1;
                if (args.Length == 2 && (args[1].ValueKind != JsonValueKind.Object ||
                    !args[1].TryGetProperty("named", out var n) || Text(n) != "minCount" ||
                    !args[1].TryGetProperty("value", out var v) || !v.TryGetInt32(out count) || count is < 1 or > 256))
                    throw new InvalidDataException("Invalid extension count.");
                rule = new HasExtensionRule(Text(args[0]), count);
            }
            else
            {
                var children = args.Select(a => Rule(a, depth + 1)).ToArray();
                rule = kind switch
                {
                    "AndRule" => new AndRule(children),
                    "OrRule" => new OrRule(children),
                    "OptionalRule" => new OptionalRule(children),
                    "RootRule" => new RootRule(children),
                    "NotRule" when children.Length == 1 => new NotRule(children[0]),
                    _ => throw new InvalidDataException("Unknown detector rule kind.")
                };
            }
            rule.Weight = weight;
            return rule;
        }

        RuleNodeBase Rule(JsonElement node, int depth) =>
            Build(node, depth) as RuleNodeBase ?? throw new InvalidDataException("Expected a rule node.");
    }

    private static void CheckProperties(JsonElement element, params string[] allowed)
    {
        if (element.EnumerateObject().Any(p => !allowed.Contains(p.Name, StringComparer.Ordinal)) ||
            element.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != element.EnumerateObject().Count())
            throw new InvalidDataException("Unknown or duplicate detector property.");
    }

    private static string Text(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.String || element.GetString() is not { Length: > 0 and <= 256 } value ||
            value.Any(char.IsControl)) throw new InvalidDataException("Invalid detector text.");
        return value;
    }

    private static void CheckPattern(string value)
    {
        try { _ = new System.Text.RegularExpressions.Regex(value, System.Text.RegularExpressions.RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100)); }
        catch (ArgumentException ex) { throw new InvalidDataException("Invalid detector pattern.", ex); }
    }

    private static double Number(JsonElement node, string key, double fallback, double min, double max)
    {
        if (!node.TryGetProperty(key, out var value)) return fallback;
        if (!value.TryGetDouble(out double n) || !double.IsFinite(n) || n < min || n > max)
            throw new InvalidDataException("Invalid detector weight or threshold.");
        return n;
    }
}
