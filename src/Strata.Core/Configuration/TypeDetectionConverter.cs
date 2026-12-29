
using CORE.Library;
using CORE.Logic.Detectors.Interfaces;

namespace CORE.ConfigsAndPolicy.Applications;

// ─────────────────────────────────────────────────────────────────────────────
//  TypeConversions — маппинг TypeDetection → TypeArtifact / TypeEntity
// ─────────────────────────────────────────────────────────────────────────────

internal static class TypeConversions
{
    public static TypeArtifact ToArtifact(TypeDetection t) => t switch
    {
        TypeDetection.Application   => TypeArtifact.Install,
        TypeDetection.Installation  => TypeArtifact.Install,
        TypeDetection.SDK           => TypeArtifact.Install,
        TypeDetection.Updaters      => TypeArtifact.Install,
        TypeDetection.Uninstaller   => TypeArtifact.Install,
        TypeDetection.Installer     => TypeArtifact.Install,

        TypeDetection.Repos         => TypeArtifact.Repos,
        TypeDetection.Data          => TypeArtifact.Data,
        TypeDetection.UserData      => TypeArtifact.UserData,
        TypeDetection.Config        => TypeArtifact.Config,
        TypeDetection.Binaries      => TypeArtifact.Binaries,
        TypeDetection.Executers     => TypeArtifact.Binaries,
        TypeDetection.Cache         => TypeArtifact.Cache,
        TypeDetection.Package       => TypeArtifact.Package,
        TypeDetection.Logs          => TypeArtifact.Logs,
        TypeDetection.Salt          => TypeArtifact.Salt,
        TypeDetection.Temp          => TypeArtifact.Temp,
        _                           => TypeArtifact.Unknow
    };

    public static TypeEntity ToEntity(TypeDetection t) => t switch
    {
        TypeDetection.Application   => TypeEntity.Application,
        TypeDetection.Installation  => TypeEntity.Application,
        TypeDetection.SDK           => TypeEntity.SDK,
        TypeDetection.Updaters      => TypeEntity.Updater,
        TypeDetection.Uninstaller   => TypeEntity.Uninstaller,
        TypeDetection.Installer     => TypeEntity.Installer,
        _                           => TypeEntity.Unknow
    };

    /// <summary>TypeEntity для Component — уточняется по TypeDetection</summary>
    public static TypeEntity ComponentEntity(TypeDetection t) => t switch
    {
        TypeDetection.SDK           => TypeEntity.SDK,
        TypeDetection.Updaters      => TypeEntity.Updater,
        TypeDetection.Uninstaller   => TypeEntity.Uninstaller,
        TypeDetection.Application   => TypeEntity.Component,
        TypeDetection.Installer     => TypeEntity.Component,
        _                           => TypeEntity.Unknow
    };
}