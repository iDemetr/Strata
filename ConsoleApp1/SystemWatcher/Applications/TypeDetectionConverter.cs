using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Applications;

public static class TypeDetectionConverter
{
    internal static TypeEntity ToEntity(TypeDetection detection)
    {
        switch (detection)
        {
            case TypeDetection.Application:
                return TypeEntity.Application;
            case TypeDetection.Updaters:
                return TypeEntity.Updater;
            case TypeDetection.Uninstaller:
                return TypeEntity.Uninstaller;
            case TypeDetection.SDK:
                return TypeEntity.SDK;
            case TypeDetection.Install:
                return TypeEntity.Application;

            case TypeDetection.Repos:
            case TypeDetection.Data:
            case TypeDetection.UserData:
            case TypeDetection.Config:
            case TypeDetection.Binaries:
            case TypeDetection.Executers:
            case TypeDetection.Cache:
            case TypeDetection.Package:
            case TypeDetection.Logs:
            case TypeDetection.Salt:
            case TypeDetection.Temp:

            case TypeDetection.Unknow:
            case TypeDetection.Version:
            case TypeDetection.Branch:
            //default:
                return TypeEntity.Unknow;
        }

        throw new Exception("Неизвестный тип TypeDetection:" + detection);
    }
    internal static TypeArtifact ToArtifact(TypeDetection detection)
    {
        if (ToEntity(detection) != TypeEntity.Unknow)
            return TypeArtifact.Entity;

        switch (detection)
        {
            case TypeDetection.Repos:
                return TypeArtifact.Repos;
            case TypeDetection.Data:
                return TypeArtifact.Data;
            case TypeDetection.UserData:
                return TypeArtifact.UserData;
            case TypeDetection.Config:
                return TypeArtifact.Config;
            case TypeDetection.Binaries:
                return TypeArtifact.Binaries;
            case TypeDetection.Cache:
                return TypeArtifact.Cache;
            case TypeDetection.Package:
                return TypeArtifact.Package;
            case TypeDetection.Logs:
                return TypeArtifact.Logs;
            case TypeDetection.Salt:
                return TypeArtifact.Salt;
            case TypeDetection.Temp:
                return TypeArtifact.Temp;

            case TypeDetection.Unknow:
            case TypeDetection.Version:
            case TypeDetection.Branch:
            case TypeDetection.Executers:
            //default:
                return TypeArtifact.Unknow;
        }

        throw new Exception("Неизвестный тип TypeDetection:" + detection);
    }
}
