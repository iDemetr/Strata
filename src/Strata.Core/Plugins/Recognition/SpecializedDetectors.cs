using CORE.Entities;
using CORE.Indexing;

namespace CORE.Modules;

/// <summary>Path and neighboring index evidence only. No target is opened.</summary>
internal sealed class SpecializedEvidence
{
    internal sealed record Candidate(string Module, string Type, string Root, string Name, string Reason);
    private sealed class Package
    {
        public bool Payload, Manifest, Notes, Opaque, StaleEvidence;
    }

    private readonly Dictionary<string, Package> packages = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> emptyFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> remoteFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> slotFiles = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    { "test", "tests", "fixtures", "testdata", "__tests__", "templates", "template", "tutorial", "tutorials", "settings", "config", "configs", "cloud", ".cache", "generated", "node_modules" };
    private static readonly HashSet<string> Private = new(StringComparer.OrdinalIgnoreCase)
    { "documents", "personal", "userdata", "user-data", "saves", "savegames", "settings", "config", "configs" };
    private static readonly HashSet<string> Docs = new(StringComparer.OrdinalIgnoreCase)
    { ".txt", ".md", ".rst", ".pdf", ".html" };
    private static readonly HashSet<string> Payload = new(StringComparer.OrdinalIgnoreCase)
    { ".pak", ".pck", ".esm", ".esp", ".esl", ".bsa", ".ba2", ".dll", ".js", ".wasm", ".xpi", ".crx" };
    private static readonly HashSet<string> Manifests = new(StringComparer.OrdinalIgnoreCase)
    { "manifest.json", "mod.json", "plugin.json", "package.json" };
    private static readonly HashSet<string> SaveFolders = new(StringComparer.OrdinalIgnoreCase)
    { "saves", "save", "savegames", "saved games", "savegame", "checkpoints", "progress" };
    private static readonly HashSet<string> SaveExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".sav", ".save", ".ess", ".srm", ".dsv", ".gam", ".sg0", ".sg1", ".hws" };
    private static readonly HashSet<string> NonProgressExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".svg", ".ico", ".dds",
      ".exe", ".dll", ".sys", ".so", ".dylib", ".js", ".wasm", ".pak",
      ".mp3", ".wav", ".ogg", ".mp4", ".avi", ".webm", ".mov" };

    private static string[] Parts(string path) => path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
    private static bool Slot(string stem)
    {
        if (stem.Length == 0) return false;
        if (stem.All(char.IsAsciiDigit)) return true;
        foreach (var prefix in new[] { "slot", "save", "checkpoint" })
            if (stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var suffix = stem[prefix.Length..].TrimStart('_', '-', ' ');
                if (suffix.Length > 0 && suffix.All(char.IsAsciiDigit)) return true;
            }
        return false;
    }

    private static bool Auxiliary(string name)
    {
        var ext = Path.GetExtension(name);
        return Docs.Contains(ext) || new[] { ".upload", ".marker", ".cache", ".json", ".ini", ".cfg", ".xml", ".yaml", ".yml", ".tmp", ".log" }
            .Contains(ext, StringComparer.OrdinalIgnoreCase) || name.Contains("_autocloud", StringComparison.OrdinalIgnoreCase);
    }

    private static bool EligibleProgressMember(string[] parts)
    {
        if (parts.Length < 2 || parts[..^1].Any(s => Excluded.Contains(s) ||
            DataRoleContext.SampleFolderName(s) || s.Equals("UserCreations", StringComparison.OrdinalIgnoreCase))) return false;
        var name = parts[^1];
        var stem = Path.GetFileNameWithoutExtension(name);
        if (Auxiliary(name) || NonProgressExtensions.Contains(Path.GetExtension(name)) ||
            DataRoleContext.SampleFileName(stem)) return false;
        return !DataRoleContext.SettingsName(stem);
    }

    private static string? RemoteRoot(string path)
    {
        var parts = Parts(path);
        for (int i = 0; i + 3 < parts.Length - 1; i++)
            if (parts[i].Equals("userdata", StringComparison.OrdinalIgnoreCase) &&
                parts[i + 1].All(char.IsAsciiDigit) && parts[i + 2].All(char.IsAsciiDigit) &&
                parts[i + 3].Equals("remote", StringComparison.OrdinalIgnoreCase))
                return string.Join(Path.DirectorySeparatorChar, parts.Take(i + 4));
        return null;
    }

    private bool Progress(string path)
    {
        var parts = Parts(path);
        if (!EligibleProgressMember(parts)) return false;
        var name = parts[^1];
        var ext = Path.GetExtension(name);
        var stem = Path.GetFileNameWithoutExtension(name);
        bool inSave = parts[..^1].Any(SaveFolders.Contains);
        bool slot = Slot(stem);
        // A named slot with a save format is stronger evidence than a numbered folder.
        if (slot && (inSave || !stem.All(char.IsAsciiDigit)) &&
            (ext.Length == 0 && inSave || SaveExtensions.Contains(ext))) return true;
        if (inSave && SaveExtensions.Contains(ext)) return true;
        // A named save directory can contain several opaque files. Generic
        // numbered directories need a surrounding save context.
        for (int i = 0; i < parts.Length - 1; i++)
            if (Slot(parts[i]) && !parts[i].All(char.IsAsciiDigit) &&
                (inSave || parts[i].StartsWith("save", StringComparison.OrdinalIgnoreCase) ||
                parts[i].StartsWith("checkpoint", StringComparison.OrdinalIgnoreCase) ||
                parts[i].StartsWith("slot", StringComparison.OrdinalIgnoreCase) &&
                slotFiles.GetValueOrDefault(string.Join(Path.DirectorySeparatorChar, parts.Take(i + 1))) >= 2)) return true;
        var remote = RemoteRoot(path);
        return remote != null && remoteFiles.GetValueOrDefault(remote) >= 2 &&
            (slot || SaveExtensions.Contains(ext));
    }
    private static (string Module, string Type, string Root)? PackagePath(string path)
    {
        var directory = Path.GetDirectoryName(path);
        for (string? p = directory; p != null; p = Path.GetDirectoryName(p))
        {
            var name = Path.GetFileName(p);
            string? type = name.Equals("mods", StringComparison.OrdinalIgnoreCase) || name.Equals("modifications", StringComparison.OrdinalIgnoreCase) ? "Mod" :
                name.Equals("plugins", StringComparison.OrdinalIgnoreCase) ? "Plugin" :
                name.Equals("extensions", StringComparison.OrdinalIgnoreCase) ? "Extension" : null;
            if (type == null) continue;
            var module = type == "Mod" ? "game-mods" : type == "Plugin" ? "app-plugins" : "browser-extensions";
            // A direct package file is its own root. Nested resources belong to
            // the immediate package directory, never to the entire container.
            string root = path;
            for (string? child = directory; child != null && !string.Equals(child, p, StringComparison.OrdinalIgnoreCase);
                 child = Path.GetDirectoryName(child)) root = child;
            var relative = Path.GetRelativePath(p, path);
            if (Parts(relative).SkipLast(1).Any(s => s.Equals("tests", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("fixtures", StringComparison.OrdinalIgnoreCase) || s.Equals("templates", StringComparison.OrdinalIgnoreCase))) return null;
            return (module, type, root);
        }
        return null;
    }

    private static bool TypedPayload(string type, string ext) => type switch
    {
        "Mod" => new[] { ".pak", ".pck", ".esm", ".esp", ".esl", ".bsa", ".ba2" }.Contains(ext, StringComparer.OrdinalIgnoreCase),
        "Plugin" => new[] { ".dll", ".js", ".wasm" }.Contains(ext, StringComparer.OrdinalIgnoreCase),
        "Extension" => new[] { ".js", ".wasm", ".xpi", ".crx" }.Contains(ext, StringComparer.OrdinalIgnoreCase),
        _ => false
    };

    internal void Observe(string path, bool stale = false, long? size = null)
    {
        // An explicitly named save format remains a candidate even when empty.
        // Empty files never corroborate a neighboring slot.
        if (size == 0 && !SaveExtensions.Contains(Path.GetExtension(path))) emptyFiles.Add(path);
        var name = Path.GetFileName(path);
        var parts = Parts(path);
        bool possibleSlot = false, possibleRemote = false;
        if (!stale && size != 0)
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (parts[i].StartsWith("slot", StringComparison.OrdinalIgnoreCase) && Slot(parts[i])) possibleSlot = true;
                if (parts[i].Equals("userdata", StringComparison.OrdinalIgnoreCase)) possibleRemote = true;
            }
        bool eligible = (possibleSlot || possibleRemote) && EligibleProgressMember(parts);
        if (possibleSlot && eligible)
            for (int i = 0; i < parts.Length - 1; i++)
                if (parts[i].StartsWith("slot", StringComparison.OrdinalIgnoreCase) && Slot(parts[i]))
                {
                    var key = string.Join(Path.DirectorySeparatorChar, parts.Take(i + 1));
                    slotFiles[key] = slotFiles.GetValueOrDefault(key) + 1;
                }
        if (possibleRemote && eligible && RemoteRoot(path) is { } remote &&
            (Slot(Path.GetFileNameWithoutExtension(name)) || SaveExtensions.Contains(Path.GetExtension(name))))
            remoteFiles[remote] = remoteFiles.GetValueOrDefault(remote) + 1;
        var pkg = PackagePath(path);
        if (pkg == null) return;
        var ext = Path.GetExtension(name);
        bool manifest = Manifests.Contains(name);
        bool payload = TypedPayload(pkg.Value.Type, ext);
        bool notes = name.Equals("readme.txt", StringComparison.OrdinalIgnoreCase) || name.Equals("readme.md", StringComparison.OrdinalIgnoreCase);
        bool opaque = !Auxiliary(name) && !payload && !Payload.Contains(ext);
        var relative = Parts(Path.GetRelativePath(pkg.Value.Root, path));
        if (relative.Take(Math.Max(0, relative.Length - 1)).Any(Private.Contains)) return;
        if (!manifest && !payload && !notes && !opaque) return;
        if (!packages.TryGetValue(pkg.Value.Root, out var value)) packages.Add(pkg.Value.Root, value = new());
        value.StaleEvidence |= stale;
        value.Manifest |= manifest;
        value.Payload |= payload;
        value.Notes |= notes;
        value.Opaque |= opaque;
    }

    internal IEnumerable<Candidate> Candidates(string path)
    {
        if (!emptyFiles.Contains(path) && Progress(path))
            yield return new("game-progress", "GameProgress", Path.GetDirectoryName(path)!, Path.GetFileName(Path.GetDirectoryName(path)) ?? "Progress",
                "Numbered slot or save-format payload in progress context; game identity and value remain unverified.");
        var pkg = PackagePath(path);
        if (pkg is not { } p || !packages.TryGetValue(p.Root, out var e) || !(e.Payload || e.Opaque && (e.Manifest || e.Notes))) yield break;
        // A payload extension in a named add-on container is a candidate.
        // Manifest alone or accompanying instructions cannot establish a package.
        var name = Path.GetFileName(p.Root);
        yield return new(p.Module, p.Type, p.Root, name,
            "Named add-on container with a package payload" + (e.Manifest ? " and manifest" : "") +
            "; package identity, host and reproducibility remain unverified." +
            (e.StaleEvidence ? " Some supporting observations are stale or unavailable." : ""));
    }

    internal static bool WeakModification(string path) => Parts(path).SkipLast(1)
        .Any(s => s.Equals("mods", StringComparison.OrdinalIgnoreCase) || s.Equals("modifications", StringComparison.OrdinalIgnoreCase));

    internal static bool PackageContent(Candidate candidate, string path)
    {
        if (candidate.Type == "GameProgress") return false;
        var parts = Parts(Path.GetRelativePath(candidate.Root, path));
        if (parts.Take(Math.Max(0, parts.Length - 1)).Any(Private.Contains)) return false;
        var stem = Path.GetFileNameWithoutExtension(path);
        return !new[] { "settings", "config", "configuration", "preferences", "user", "userdata" }
            .Contains(stem, StringComparer.OrdinalIgnoreCase);
    }

    internal static string? MemberRole(Candidate candidate, string path)
    {
        if (candidate.Type == "GameProgress") return "GameProgress";
        var parts = Parts(Path.GetRelativePath(candidate.Root, path));
        if (parts.Take(Math.Max(0, parts.Length - 1)).Any(Private.Contains)) return null;
        var name = Path.GetFileName(path);
        if (Docs.Contains(Path.GetExtension(name)) || Manifests.Contains(name)) return null;
        if (Auxiliary(name)) return null;
        return candidate.Type == "Mod" ? "Modification" : candidate.Type;
    }

    internal static EntityProposalLink[] Hosts(Candidate candidate, IEnumerable<Entity> nodes)
    {
        return nodes.Where(n => n.TypeId == "Installation").Where(n =>
        {
            var root = n.Facts.FirstOrDefault(f => f.Property == "InstallationRoot")?.Value ??
                Path.GetDirectoryName(n.Facts.FirstOrDefault(f => f.Property == "Executable")?.Value);
            return root != null && !n.Facts.Any(f => f.Property == "ExcludedPath" && EntityGraph.Within(candidate.Root, f.Value)) &&
                !string.Equals(Path.GetPathRoot(root), root, StringComparison.OrdinalIgnoreCase) &&
                EntityGraph.Within(candidate.Root, root);
        }).Select(n => new EntityProposalLink(n.Id, Relation.Usage)).ToArray();
    }
}

internal sealed class SpecializedDetector(string id, string type)
    : StrataModule(id, id, ModuleKind.Recognition, "Recognizes " + type + " candidates from saved index evidence."), IEntityDetector
{

    public IEnumerable<EntityProposal> Detect(EntityGraph observations)
    {
        var files = observations.Nodes.Values.Where(n => n.Resource is { Kind: "File" }).ToArray();
        var index = new SpecializedEvidence();
        foreach (var file in files) index.Observe(file.Resource!.Location, file.Resource.State != ObservationState.Fresh, file.Resource.LogicalBytes);
        var groups = new Dictionary<string, (SpecializedEvidence.Candidate Candidate, List<string> Members, List<(string, string)> Roles)>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var path = file.Resource!.Location;
            foreach (var candidate in index.Candidates(path).Where(c => c.Module == Id))
            {
                if (!groups.TryGetValue(candidate.Root, out var group))
                    groups.Add(candidate.Root, group = (candidate, [], []));
                group.Members.Add(file.Id);
                if (SpecializedEvidence.MemberRole(candidate, path) is { } role) group.Roles.Add((file.Id, role));
                if (SpecializedEvidence.PackageContent(candidate, path)) group.Roles.Add((file.Id, "PackageContent"));
            }
        }
        var hosts = observations.Nodes.Values.Where(n => n.TypeId == "Installation").ToArray();
        foreach (var group in groups.Values)
        {
            var c = group.Candidate;
            yield return new EntityProposal(c.Root, type, c.Name, [.. group.Members], c.Root, c.Reason,
                (type == "GameProgress" ? "ProgressScope" : "AddOnName", c.Name), ("DetectorKind", type), (type == "GameProgress" ? "Role" : "PackageKind", type))
            {
                Links = SpecializedEvidence.Hosts(c, hosts),
                MemberRoles = [.. group.Roles]
            };
        }
    }
}

public sealed partial class ModuleRegistry
{
    internal SpecializedDetector[] SpecializedDetectors() => Active<SpecializedDetector>().ToArray();
}
