using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Applications.Assembly;

// ─────────────────────────────────────────────────────────────────────────────
//  Намерение сборщика для каждого типа детекции
// ─────────────────────────────────────────────────────────────────────────────

internal enum BuildIntent
{
    /// <summary> Application / Install — строим полную цепочку Namespace→Product→Release→Artifact </summary>
    ReleaseArtifact,

    /// <summary> SDK / Updater / Uninstaller — Component релиза или продукта </summary>
    Component,

    /// <summary> Data / Cache / Config / Logs и т.д. — ProductArtifact без Release </summary>
    ProductArtifact,

    /// <summary> Unknown — кладём в Namespace.Artifacts как orphan </summary>
    Orphan,

    /// <summary> Незаконная операция </summary>
    Illegal
}

internal static class DetectionIntent
{
    static readonly Dictionary<TypeDetection, BuildIntent> Map = new()
    {
        [TypeDetection.Application]     = BuildIntent.ReleaseArtifact,
        [TypeDetection.Installation]    = BuildIntent.ReleaseArtifact,

        [TypeDetection.Version]         = BuildIntent.Illegal,
        [TypeDetection.Branch]          = BuildIntent.Illegal,
        [TypeDetection.Arch]            = BuildIntent.Illegal,
        [TypeDetection.Repos]           = BuildIntent.Illegal,

        [TypeDetection.SDK]             = BuildIntent.Component,
        [TypeDetection.Updaters]        = BuildIntent.Component,
        [TypeDetection.Installer]       = BuildIntent.Component,
        [TypeDetection.Uninstaller]     = BuildIntent.Component,

        [TypeDetection.Data]            = BuildIntent.ProductArtifact,
        [TypeDetection.UserData]        = BuildIntent.ProductArtifact,
        [TypeDetection.Config]          = BuildIntent.ProductArtifact,
        [TypeDetection.Cache]           = BuildIntent.ProductArtifact,
        [TypeDetection.Logs]            = BuildIntent.ProductArtifact,
        [TypeDetection.Binaries]        = BuildIntent.ProductArtifact,
        [TypeDetection.Executers]       = BuildIntent.ProductArtifact,
        [TypeDetection.Package]         = BuildIntent.ProductArtifact,
        [TypeDetection.Temp]            = BuildIntent.ProductArtifact,
        [TypeDetection.Salt]            = BuildIntent.ProductArtifact,

        [TypeDetection.Unknow]          = BuildIntent.Orphan,
    };

    public static BuildIntent Resolve(TypeDetection t)
        => Map.TryGetValue(t, out var intent) ? intent : BuildIntent.Orphan;

    public static bool RequiresRelease(TypeDetection t) => Resolve(t) == BuildIntent.ReleaseArtifact;
    public static bool IsComponent(TypeDetection t) => Resolve(t) == BuildIntent.Component;
    public static bool IsOrphan(TypeDetection t) => Resolve(t) == BuildIntent.Orphan;
}