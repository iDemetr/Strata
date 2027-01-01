using CORE.Plugins.Configuration;
using CORE.Indexing;

namespace CORE.Entities;

/// <summary>Shared contextual role hints. These describe purpose only and never establish ownership.</summary>
internal static class DataRoleContext
{
    public static string[] Roles(string path, string kind, string[] roles, bool repositoryContext,
        StorageRoleSettings? rules = null)
    {
        var initial = roles.Concat(kind == "File" && rules != null && SettingsHint(path, rules) ? ["Settings"] : Array.Empty<string>())
            .Concat(kind == "File" && rules != null && StorageRoles.HasCacheOrTempFolder(path, rules)
                ? ["CacheOrTemporaryContext"] : Array.Empty<string>())
            .Distinct(StringComparer.Ordinal).ToArray();
        return [.. initial.Concat(ContextRoles(path, kind, initial, repositoryContext).Select(f => f.Role)).Distinct(StringComparer.Ordinal)];
    }

    public static bool SettingsHint(string path, StorageRoleSettings rules)
    {
        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        var name = Path.GetFileNameWithoutExtension(parts[^1]);
        return rules.SettingsExtensions.Contains(Path.GetExtension(parts[^1])) &&
            (rules.SettingsNames.Contains(name) || parts.Take(parts.Length - 1).Any(rules.SettingsNames.Contains));
    }

    public static EntityFact[] Explain(string path, string kind, IEnumerable<string> existingRoles,
        Evidence origin, IEnumerable<Evidence>? repositoryEvidence = null)
    {
        var roles = existingRoles.ToHashSet(StringComparer.Ordinal);
        var repository = repositoryEvidence?.ToArray() ?? [];
        return [.. ContextRoles(path, kind, roles, repository.Length > 0).SelectMany(h =>
            h.Role == "ProjectContent" ? repository.Select(e => new EntityFact("Role", h.Role, e)) :
                [new EntityFact("Role", h.Role, origin with
                { Source = "StorageContext", Scope = path, Status = "CandidateOnly", Reason = h.Reason })])];
    }

    private static IEnumerable<(string Role, string Reason)> ContextRoles(string path, string kind,
        IEnumerable<string> existingRoles, bool repositoryContext)
    {
        var roles = existingRoles.ToHashSet(StringComparer.Ordinal);
        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        var folders = kind == "File" ? parts.Take(Math.Max(0, parts.Length - 1)).ToArray() : parts;
        bool Folder(params string[] names) => folders.Any(s => names.Contains(s, StringComparer.OrdinalIgnoreCase));
        if (kind == "File" && roles.All(r => r is "Unknown" or "Protected") && repositoryContext && roles.Add("ProjectContent"))
            yield return ("ProjectContent", "Repository context.");
        if (Folder("Mods", "Modifications") && roles.Add("Modification"))
            yield return ("Modification", "Modification folder context.");
        if (Folder("Diagnostics", "CrashReports", "CrashDumps") && roles.Add("Diagnostics"))
            yield return ("Diagnostics", "Diagnostic folder context.");
    }
}
