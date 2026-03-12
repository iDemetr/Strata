
using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Applications;

// ─────────────────────────────────────────────────────────────────────────────
//  Намерение сборщика для каждого типа детекции
// ─────────────────────────────────────────────────────────────────────────────

internal enum BuildIntent
{
    /// <summary>Application / Install — строим полную цепочку Namespace→Product→Release→Artifact</summary>
    RequiresRelease,

    /// <summary>SDK / Updater / Uninstaller — Component внутри ReleaseArtifact</summary>
    IsComponent,

    /// <summary>Data / Cache / Config / Logs и т.д. — ProductArtifact без Release</summary>
    ProductArtifact,

    /// <summary>Unknown — кладём в Namespace.Artifacts как orphan</summary>
    Orphan
}

internal static class DetectionIntent
{
    static readonly Dictionary<TypeDetection, BuildIntent> Map = new()
    {
        [TypeDetection.Application]     = BuildIntent.RequiresRelease,
        [TypeDetection.Install]         = BuildIntent.RequiresRelease,
        [TypeDetection.Version]         = BuildIntent.RequiresRelease,
        [TypeDetection.Branch]          = BuildIntent.RequiresRelease,

        [TypeDetection.SDK]             = BuildIntent.IsComponent,
        [TypeDetection.Updaters]        = BuildIntent.IsComponent,
        [TypeDetection.Uninstaller]     = BuildIntent.IsComponent,

        [TypeDetection.Data]            = BuildIntent.ProductArtifact,
        [TypeDetection.UserData]        = BuildIntent.ProductArtifact,
        [TypeDetection.Config]          = BuildIntent.ProductArtifact,
        [TypeDetection.Cache]           = BuildIntent.ProductArtifact,
        [TypeDetection.Logs]            = BuildIntent.ProductArtifact,
        [TypeDetection.Binaries]        = BuildIntent.ProductArtifact,
        [TypeDetection.Executers]       = BuildIntent.ProductArtifact,
        [TypeDetection.Package]         = BuildIntent.ProductArtifact,
        [TypeDetection.Repos]           = BuildIntent.ProductArtifact,
        [TypeDetection.Temp]            = BuildIntent.ProductArtifact,
        [TypeDetection.Salt]            = BuildIntent.ProductArtifact,

        [TypeDetection.Unknow]          = BuildIntent.Orphan,
    };

    public static BuildIntent Resolve(TypeDetection t)
        => Map.TryGetValue(t, out var intent) ? intent : BuildIntent.Orphan;

    public static bool RequiresRelease(TypeDetection t) => Resolve(t) == BuildIntent.RequiresRelease;
    public static bool IsComponent(TypeDetection t) => Resolve(t) == BuildIntent.IsComponent;
    public static bool IsOrphan(TypeDetection t) => Resolve(t) == BuildIntent.Orphan;
}