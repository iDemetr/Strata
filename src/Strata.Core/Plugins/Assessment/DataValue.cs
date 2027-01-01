using CORE.Entities;

namespace CORE.Modules;

public sealed record DataValueAssessment(string Source, string Value, string Reproducibility,
    string Recommendation, string Reason, string Uncertainty);

/// <summary>Assesses observed purpose hints. Implementations must not perform I/O or authorize actions.</summary>
public interface IDataValueAssessor
{
    string Id { get; }
    DataValueAssessment[] Assess(string path, string kind, string[] roles, ObservationState state);
}

/// <summary>Optional saved-index context. Counts and names are hints, never ownership evidence.</summary>
public sealed record DataValueContext(bool Fixture, bool Bundled, bool ModificationPayload, string[] Sources)
{
    public bool ModificationDocumentation { get; init; }
}

/// <summary>Assessors may use aggregate context without changing existing assessor implementations.</summary>
public interface IContextualDataValueAssessor : IDataValueAssessor
{
    DataValueAssessment[] Assess(string path, string kind, string[] roles, ObservationState state, DataValueContext context);
}

internal sealed class DataValueModule(IDataValueAssessor assessor)
    : StrataModule(assessor.Id, assessor.Id, ModuleKind.Assessment, "Assesses possible data value and reproducibility."),
      IContextualDataValueAssessor
{
    public DataValueAssessment[] Assess(string path, string kind, string[] roles, ObservationState state) =>
        assessor.Assess(path, kind, roles, state).Select(a => a with { Source = Id }).ToArray();

    public DataValueAssessment[] Assess(string path, string kind, string[] roles, ObservationState state, DataValueContext context) =>
        (assessor is IContextualDataValueAssessor contextual ? contextual.Assess(path, kind, roles, state, context) :
            assessor.Assess(path, kind, roles, state)).Select(a => a with { Source = Id }).ToArray();
}

internal sealed class StandardDataValueAssessor : IContextualDataValueAssessor
{
    public string Id => ModuleRegistry.DataValueModule;

    public DataValueAssessment[] Assess(string path, string kind, string[] roles, ObservationState state) =>
        Assess(path, kind, roles, state, new(false, false, false, []));

    public DataValueAssessment[] Assess(string path, string kind, string[] roles, ObservationState state, DataValueContext context)
    {
        var result = new List<DataValueAssessment>();
        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        var folders = kind == "File" ? parts.Take(Math.Max(0, parts.Length - 1)).ToArray() : parts;
        bool Folder(params string[] names) => folders.Any(p => names.Contains(p, StringComparer.OrdinalIgnoreCase));
        bool Role(params string[] names) => roles.Any(r => names.Contains(r, StringComparer.Ordinal));
        void Add(string value, string reproducibility, string recommendation, string reason, string uncertainty) =>
            result.Add(new(Id, value, reproducibility, recommendation, reason, uncertainty));

        bool addon = folders.Any(p => new[] { "mods", "modifications", "plugins", "extensions" }.Contains(p, StringComparer.OrdinalIgnoreCase));
        var fileName = kind == "File" ? Path.GetFileName(path) : "";
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        bool packageNotes = addon && new[] { ".txt", ".md", ".rst", ".pdf", ".html" }.Contains(ext, StringComparer.OrdinalIgnoreCase) &&
            (new[] { "readme", "install", "installation", "instructions", "license", "changelog", "credits" }.Contains(stem, StringComparer.OrdinalIgnoreCase) ||
             Folder("docs", "documentation"));
        bool saveSample = Role("Save", "GameProgress") &&
            (folders.Any(DataRoleContext.SampleFolderName) || DataRoleContext.TemplateFileName(stem));
        bool sample = Folder("tests", "test", "fixtures", "testdata", "__tests__") || saveSample;
        int addonIndex = Array.FindLastIndex(folders, p => new[] { "mods", "modifications", "plugins", "extensions" }.Contains(p, StringComparer.OrdinalIgnoreCase));
        bool privateAddon = addonIndex >= 0 && folders.Skip(addonIndex + 1).Any(p =>
            new[] { "documents", "personal", "userdata", "user-data", "settings", "config", "configs", "saves", "savegames" }.Contains(p, StringComparer.OrdinalIgnoreCase));
        bool marker = new[] { ".upload", ".marker" }.Contains(ext, StringComparer.OrdinalIgnoreCase) ||
            fileName.Contains("_autocloud", StringComparison.OrdinalIgnoreCase);
        bool explicitPersonalRole = Role("Settings", "Save", "GameProgress");
        bool modSettings = addonIndex == folders.Length - 1 && addonIndex >= 0 && Role("Personal") &&
            new[] { ".ini", ".cfg", ".config" }.Contains(ext, StringComparer.OrdinalIgnoreCase) &&
            !Role("PackageContent", "ModificationDocumentation") && !context.ModificationPayload && !context.Bundled;
        bool packageContent = Role("PackageContent") || context.ModificationPayload && !explicitPersonalRole;
        bool operational = context.Fixture || context.Bundled || Role("ModificationDocumentation") || packageNotes || sample || marker || packageContent;
        void Operational(string reason, string recommendation, string uncertainty)
        {
            if (!result.Any(a => a.Value == "Operational")) Add("Operational", "PossiblyReproducible", recommendation, reason, uncertainty);
        }
        if (operational)
            Operational(context.Fixture ? "Test or fixture structure suggests sample data." :
                Role("ModificationDocumentation") ? "Documentation accompanies a modification package." : "Package or resource structure suggests supplied content.", "Review manually",
                "Local changes and the availability of another copy are unknown; file role hints may conflict.");
        if ((!packageContent || explicitPersonalRole && !sample) && !packageNotes && !marker && !saveSample &&
            (Role("Settings") || !context.Fixture && Role("Save", "GameProgress") ||
            !context.Fixture && modSettings || Role("Personal") && (!addon || privateAddon) && !Role("ModificationDocumentation") ||
            !addon && !context.Fixture && !context.Bundled && !Role("ModificationDocumentation", "Plugin", "Extension") && Role("Content")))
            Add("PotentialUserValue", "Unknown", "Review for backup",
                "Role hints indicate user-created or user-specific content.",
                "Purpose and ownership are unverified.");
        if (Folder(".git"))
            Add("PotentialProjectHistory", "Unknown", "Review for backup",
                "Git metadata context may contain local history and configuration.",
                "Remote availability and completeness are unknown.");
        else if (Folder("node_modules", ".venv", "venv", "target", "obj", "bin", "dist", "build") ||
                 Role("Dependencies", "Generated", "ReproducibleResource"))
            Operational(
                "Dependency or build output context suggests generated content.",
                "Usually reproducible; review if needed",
                "Local changes and the availability of inputs are unknown.");
        else if (!packageContent && (Role("Repository", "Source") || !context.Fixture && !context.Bundled && Role("ProjectContent")))
            Add("PotentialProjectContent", "Unknown", "Review for backup",
                "Repository or project context suggests source or project content.",
                "Tracked status and availability of another copy are unknown.");
        if (Role("Log", "Logs", "Diagnostics"))
            Add("Diagnostic", "Unknown", "Review diagnostic value",
                "Diagnostic role hints suggest troubleshooting information.",
                "Logs may contain unique or personal information.");
        if (Role("Cache", "Temporary", "CacheOrTemporaryContext"))
            Operational(
                "Cache or temporary role hints suggest operational data.",
                "Usually reproducible; review if needed",
                "Context alone cannot establish that the data can be regenerated.");
        if (result.Count == 0)
            Add("Unknown", "Unknown", "Review manually", "No supported value hint.",
                "Value and reproducibility are unknown.");
        return result.ToArray();
    }
}
