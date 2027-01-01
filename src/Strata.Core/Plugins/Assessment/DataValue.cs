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

internal sealed class DataValueModule(IDataValueAssessor assessor)
    : StrataModule(assessor.Id, assessor.Id, ModuleKind.Assessment, "Assesses possible data value and reproducibility."),
      IDataValueAssessor
{
    public DataValueAssessment[] Assess(string path, string kind, string[] roles, ObservationState state) =>
        assessor.Assess(path, kind, roles, state).Select(a => a with { Source = Id }).ToArray();
}

internal sealed class StandardDataValueAssessor : IDataValueAssessor
{
    public string Id => ModuleRegistry.DataValueModule;

    public DataValueAssessment[] Assess(string path, string kind, string[] roles, ObservationState state)
    {
        var result = new List<DataValueAssessment>();
        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        var folders = kind == "File" ? parts.Take(Math.Max(0, parts.Length - 1)).ToArray() : parts;
        bool Folder(params string[] names) => folders.Any(p => names.Contains(p, StringComparer.OrdinalIgnoreCase));
        bool Role(params string[] names) => roles.Any(r => names.Contains(r, StringComparer.Ordinal));
        void Add(string value, string reproducibility, string recommendation, string reason, string uncertainty) =>
            result.Add(new(Id, value, reproducibility, recommendation, reason, uncertainty));

        if (Role("Save", "Settings", "Modification", "Personal", "Content"))
            Add("PotentialUserValue", "Unknown", "Review for backup",
                "Role hints indicate user-created or user-specific content.",
                "Purpose and ownership are unverified.");
        if (Folder(".git"))
            Add("PotentialProjectHistory", "Unknown", "Review for backup",
                "Git metadata context may contain local history and configuration.",
                "Remote availability and completeness are unknown.");
        else if (Folder("node_modules", ".venv", "venv", "target", "obj", "bin", "dist", "build") ||
                 Role("Dependencies", "Generated", "ReproducibleResource"))
            Add("Operational", "PossiblyReproducible", "Usually reproducible; review if needed",
                "Dependency or build output context suggests generated content.",
                "Local changes and the availability of inputs are unknown.");
        else if (Role("Repository", "ProjectContent", "Source"))
            Add("PotentialProjectContent", "Unknown", "Review for backup",
                "Repository or project context suggests source or project content.",
                "Tracked status and availability of another copy are unknown.");
        if (Role("Log", "Logs", "Diagnostics"))
            Add("Diagnostic", "Unknown", "Review diagnostic value",
                "Diagnostic role hints suggest troubleshooting information.",
                "Logs may contain unique or personal information.");
        if (Role("Cache", "Temporary", "CacheOrTemporaryContext"))
            Add("Operational", "PossiblyReproducible", "Usually reproducible; review if needed",
                "Cache or temporary role hints suggest operational data.",
                "Context alone cannot establish that the data can be regenerated.");
        if (result.Count == 0)
            Add("Unknown", "Unknown", "Review manually", "No supported value hint.",
                "Value and reproducibility are unknown.");
        return result.ToArray();
    }
}
