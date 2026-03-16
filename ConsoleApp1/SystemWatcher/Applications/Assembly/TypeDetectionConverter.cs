using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Applications.Assembly;

// ─────────────────────────────────────────────────────────────────────────────
//  TypeConversions — маппинг TypeDetection → TypeArtifact / TypeEntity
// ─────────────────────────────────────────────────────────────────────────────

internal static class TypeConversions
{
    public static TypeArtifact ToArtifact(TypeDetection t) => t switch
    {
        TypeDetection.Application   => TypeArtifact.Install,
        TypeDetection.Install       => TypeArtifact.Install,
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
        TypeDetection.SDK           => TypeArtifact.Install,
        TypeDetection.Updaters      => TypeArtifact.Install,
        TypeDetection.Uninstaller   => TypeArtifact.Install,
        _                           => TypeArtifact.Unknow
    };

    public static TypeEntity ToEntity(TypeDetection t) => t switch
    {
        TypeDetection.Application   => TypeEntity.Application,
        TypeDetection.Install       => TypeEntity.Application,
        TypeDetection.SDK           => TypeEntity.SDK,
        TypeDetection.Updaters      => TypeEntity.Updater,
        TypeDetection.Uninstaller   => TypeEntity.Uninstaller,
        _                           => TypeEntity.Unknow
    };

    /// <summary>TypeEntity для Component — уточняется по TypeDetection</summary>
    public static TypeEntity ComponentEntity(TypeDetection t) => t switch
    {
        TypeDetection.SDK           => TypeEntity.SDK,
        TypeDetection.Updaters      => TypeEntity.Updater,
        TypeDetection.Uninstaller   => TypeEntity.Uninstaller,
        TypeDetection.Application   => TypeEntity.Component,
        TypeDetection.Install       => TypeEntity.Component,
        _                           => TypeEntity.Unknow
    };
}

    //internal static TypeArtifact ToArtifact(TypeDetection detection)
    //{
    //    if (ToEntity(detection) != TypeEntity.Unknow)
    //        return TypeArtifact.Entity;

    //    switch (detection)
    //    {
    //        case TypeDetection.Repos:
    //            return TypeArtifact.Repos;
    //        case TypeDetection.Data:
    //            return TypeArtifact.Data;
    //        case TypeDetection.UserData:
    //            return TypeArtifact.UserData;
    //        case TypeDetection.Config:
    //            return TypeArtifact.Config;
    //        case TypeDetection.Binaries:
    //            return TypeArtifact.Binaries;
    //        case TypeDetection.Cache:
    //            return TypeArtifact.Cache;
    //        case TypeDetection.Package:
    //            return TypeArtifact.Package;
    //        case TypeDetection.Logs:
    //            return TypeArtifact.Logs;
    //        case TypeDetection.Salt:
    //            return TypeArtifact.Salt;
    //        case TypeDetection.Temp:
    //            return TypeArtifact.Temp;

    //        case TypeDetection.Unknow:
    //        case TypeDetection.Version:
    //        case TypeDetection.Branch:
    //        case TypeDetection.Executers:
    //        //default:
    //            return TypeArtifact.Unknow;
    //    }

    //    throw new Exception("Неизвестный тип TypeDetection:" + detection);
    //}