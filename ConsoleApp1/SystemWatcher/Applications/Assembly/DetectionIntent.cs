using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Applications.Assembly;

// ─────────────────────────────────────────────────────────────────────────────
//  Намерение сборщика для каждого типа детекции
// ─────────────────────────────────────────────────────────────────────────────

internal enum BuildIntent
{
    /// <summary>Application / Install — строим полную цепочку Namespace→Product→Release→Artifact</summary>
    ReleaseArtifact,

    /// <summary>Data / Cache / Config / Logs и т.д. — ProductArtifact без Release</summary>
    ProductArtifact,

    /// <summary>SDK / Updater / Uninstaller — Component внутри ReleaseArtifact</summary>
    IsComponent,

    /// <summary>Unknown — кладём в Namespace.Artifacts как orphan</summary>
    Orphan
}

internal static class DetectionIntent
{
    static readonly Dictionary<TypeDetection, BuildIntent> Map = new()
    {
        [TypeDetection.Application]     = BuildIntent.ReleaseArtifact,
        [TypeDetection.Install]         = BuildIntent.ReleaseArtifact,
        [TypeDetection.Version]         = BuildIntent.ReleaseArtifact,
        [TypeDetection.Branch]          = BuildIntent.ReleaseArtifact,
        [TypeDetection.Arch]            = BuildIntent.ReleaseArtifact,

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

    public static bool RequiresRelease(TypeDetection t) => Resolve(t) == BuildIntent.ReleaseArtifact;
    public static bool IsComponent(TypeDetection t) => Resolve(t) == BuildIntent.IsComponent;
    public static bool IsOrphan(TypeDetection t) => Resolve(t) == BuildIntent.Orphan;
}