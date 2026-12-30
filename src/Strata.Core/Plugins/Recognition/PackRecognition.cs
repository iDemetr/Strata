using System.IO.Enumeration;
using System.Text.Json;
using System.Text.Json.Serialization;
using CORE.Library;
using CORE.Logic.Detectors;
using CORE.Plugins.Configuration;

namespace CORE.Modules;

public sealed record PackHint(string Source, string RuleId, string Role, string? Owner, string[] Evidence);
public sealed record PackConflict(string Source, string RuleId, string Against, string Reason);

internal sealed record PackDocument(string? Id, int ApiVersion, PackRule[]? Rules);
internal sealed record PackRule(string? Id, string? Folder, string? File, string? Role, string? Owner, string? ParentFile = null);

internal sealed class PackRecognitionModule(string id, PackRule[] rules)
    : StrataModule(id, id, ModuleKind.Recognition, "Local declarative recognition pack."), IRecognitionModule
{
    internal IEnumerable<string> Folders => rules.Select(rule => rule.Folder!);

    public FolderReport Inspect(FolderObservation observation, AppLibrary? library)
    {
        var folder = Path.GetFileName(observation.Path);
        var hints = new List<PackHint>();
        foreach (var rule in rules)
        {
            if (!string.Equals(folder, rule.Folder, StringComparison.OrdinalIgnoreCase)) continue;
            if (rule.ParentFile != null && observation.HasParentFile?.Invoke(rule.ParentFile) != true) continue;
            var files = observation.Entries.Where(file =>
                FileSystemName.MatchesSimpleExpression(rule.File!, file, ignoreCase: true)).ToArray();
            if (files.Length == 0) continue;
            hints.Add(new(Id, rule.Id!, rule.Role!, rule.Owner,
                [ $"Folder: {folder}", .. files.Select(file => $"File: {file}"),
                    .. (rule.ParentFile == null ? Array.Empty<string>() : new[] { "Parent file: " + rule.ParentFile }) ]));
        }
        return new FolderReport(observation.Path, "NoMatch", [], []) { PackHints = hints.ToArray() };
    }
}

public sealed partial class ModuleRegistry
{
    // Loads data only. No assembly, command or filesystem action is accepted.
    public void AddRecognitionPack(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        PackDocument? pack;
        try
        {
            pack = JsonSerializer.Deserialize<PackDocument>(json, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                AllowDuplicateProperties = false
            });
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid recognition pack JSON: {ex.Message}", ex);
        }

        if (pack is null || !ValidId(pack.Id))
            throw new InvalidDataException("Pack id must contain only letters, digits, dots, underscores or hyphens.");
        if (pack.ApiVersion != CurrentApiVersion)
            throw new InvalidDataException($"Pack '{pack.Id}' uses API version {pack.ApiVersion}; expected {CurrentApiVersion}.");
        if (modules.ContainsKey(pack.Id!))
            throw new InvalidDataException($"Duplicate module id '{pack.Id}'.");
        if (pack.Rules is null || pack.Rules.Length == 0)
            throw new InvalidDataException($"Pack '{pack.Id}' must contain at least one rule.");

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in pack.Rules)
        {
            if (rule is null || !ValidId(rule.Id) || !ids.Add(rule.Id!))
                throw new InvalidDataException($"Pack '{pack.Id}' has a missing, invalid or duplicate rule id.");
            if (!ValidName(rule.Folder, allowWildcards: false))
                throw new InvalidDataException($"Rule '{rule.Id}' requires a literal folder name without paths or wildcards.");
            if (!ValidName(rule.File, allowWildcards: true))
                throw new InvalidDataException($"Rule '{rule.Id}' requires a filename pattern using only * and ? as wildcards.");
            if (rule.ParentFile != null && !PluginSettings.LiteralFileName(rule.ParentFile))
                throw new InvalidDataException($"Rule '{rule.Id}' requires a literal parent filename.");
            if (string.IsNullOrWhiteSpace(rule.Role) || (rule.Owner is not null && string.IsNullOrWhiteSpace(rule.Owner)))
                throw new InvalidDataException($"Rule '{rule.Id}' requires a role and a nonempty owner if supplied.");
        }
        Register(new PackRecognitionModule(pack.Id!, pack.Rules));
    }

    private static bool ValidId(string? value) =>
        !string.IsNullOrEmpty(value) && char.IsAsciiLetterOrDigit(value[0]) &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    private static bool ValidName(string? value, bool allowWildcards) =>
        !string.IsNullOrWhiteSpace(value) && value is not "." and not ".." &&
        !value.Any(c => char.IsControl(c) || "<>:\\/\"|".Contains(c) ||
            (!allowWildcards && c is '*' or '?'));
}

internal static class PackEvidence
{
    internal static PackConflict[] Conflicts(FolderHint[] observed, OwnerHint[] owners, PackHint[] hints)
    {
        var conflicts = new List<PackConflict>();
        foreach (var hint in hints)
        {
            foreach (var candidate in observed)
            {
                // Detector IDs are stable role names for the bundled folder profiles.
                if (!string.Equals(hint.Role, candidate.Detector, StringComparison.OrdinalIgnoreCase))
                    conflicts.Add(new(hint.Source, hint.RuleId, $"observed:{candidate.Detector}",
                        $"Pack role '{hint.Role}' differs from observed detector '{candidate.Detector}' " +
                        $"(score {candidate.Score}; {string.Join(", ", candidate.Reasons)})."));
            }
            if (hint.Owner is not null)
                foreach (var owner in owners)
                    if (!string.Equals(hint.Owner, owner.Name, StringComparison.OrdinalIgnoreCase))
                        conflicts.Add(new(hint.Source, hint.RuleId, $"observed-owner:{owner.Name}",
                            $"Pack owner '{hint.Owner}' differs from observed owner candidate '{owner.Name}' " +
                            $"({owner.Reason}; segment {owner.Segment})."));
            foreach (var other in hints)
            {
                if (ReferenceEquals(hint, other)) continue;
                if (!string.Equals(hint.Role, other.Role, StringComparison.OrdinalIgnoreCase) ||
                    (hint.Owner is not null && other.Owner is not null &&
                     !string.Equals(hint.Owner, other.Owner, StringComparison.OrdinalIgnoreCase)))
                    conflicts.Add(new(hint.Source, hint.RuleId, $"pack:{other.Source}/{other.RuleId}",
                        $"Pack role/owner '{hint.Role}/{hint.Owner}' differs from '{other.Role}/{other.Owner}'."));
            }
        }
        return conflicts.ToArray();
    }
}