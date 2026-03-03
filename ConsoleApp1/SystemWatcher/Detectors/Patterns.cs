using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ConsoleApp1.SystemWatcher.Detectors;

internal enum TypeDetection
{
    Repos, Application, Install, Data, UserData, Config, Updaters, Uninstaller, Binaries, Executers, Cache, Package, SDK, Logs, Salt, Temp, Unknow, Version, Branch
}

internal record struct DetectionPattern(string PatternIdentifier)
{
    /// <summary>
    /// Идентификатор паттерна
    /// </summary>
    internal string PatternIdentifier { get; init; } = PatternIdentifier;
    /// <summary>
    /// Тип детектора
    /// </summary>
    internal TypeDetection Type { get; init; }
    /// <summary>
    /// Опциональное требование к пути дирректори
    /// </summary>
    internal string? RequiredRoot { get; init; } = null;

    /// <summary>
    /// Обязательные компоненты для детекции
    /// </summary>
    internal List<string>? RequiredItems;

    /// <summary>
    /// Хотябы 1 компонент должен быть для детекции
    /// </summary>
    internal List<string>? AnyRequiredItems;
    /// <summary>
    /// Опциональные компоненты для детекции - больше детектов - лучше
    /// </summary>
    internal List<string>? OptionalItems;

    /// <summary>
    /// Регулярные выражения, для определения имени
    /// </summary>
    internal List<string>? NamePatterns;
    /// <summary>
    /// Регулярные выражения, для определения домена\вендора
    /// </summary>
    internal List<string>? DomenPatterns;
    /// <summary>
    /// Регулярные выражения, для определения ветки приложения - stable, insiders...
    /// </summary>
    internal List<string>? BranchPatterns;
    /// <summary>
    /// 
    /// </summary>
    internal string? VersionPattern;
    /// <summary>
    /// 
    /// </summary>
    internal string?  VersionFilePattern;
}

internal static class Patterns
{
    static internal DetectionPattern WinStorePattern = new("Windows Store")
    {
        Type = TypeDetection.Application,

        RequiredItems = new()
        {
            "AppxSignature.*",
            "AppxBlockMap.*"
        },
        AnyRequiredItems = new()
        {
            "AppxManifest.*",
            "AppxMetadata.*",
        },

        NamePatterns = new() { @"\.([^\\_]+?)(?=_\d+(?:\.\d+)+_)" },
        DomenPatterns = new() { @"\\([^\\]+?)\." },
        BranchPatterns = new() { @"\.([^_]+)(?=_\d+)" },
        VersionPattern = @"(\d+(?:\.\d+)*)"
    };

    static internal DetectionPattern PackagePattern = new("Package")
    {
        Type = TypeDetection.Package,

        AnyRequiredItems = new()
        {
            @"package|pack$",
            @"\.cat",
            @"\.inf",
            @"nuget",
        },
    };

    static internal DetectionPattern ExecutersPattern = new("Executers")
    {
        Type = TypeDetection.Executers,

        AnyRequiredItems = new()
        {
            @"\.exe",
            @"\.msi",
            @"\.bat",
            @"\.ps1",
        },
    };

    static internal DetectionPattern UpdaterPattern = new("Updater")
    {
        Type = TypeDetection.Updaters,

        RequiredItems = new()
        {
            "update",
        },
    };

    static internal DetectionPattern UninstallerPattern = new("Uninstaller")
    {
        Type = TypeDetection.Uninstaller,

        RequiredItems = new()
        {
            "(unis)|(unins)",
        },
    };

    static internal DetectionPattern BinaryDirPattern = new("Binary")
    {
        Type = TypeDetection.Binaries,

        RequiredItems = new()
        {
            @"\.dll",
        }
    };

    static internal DetectionPattern DataDirPattern = new("DataDir")
    {
        Type = TypeDetection.Data,

        AnyRequiredItems = new()
        {
            "data",
            "resources",
            "license",
            "(local)|(localization)",
            @"^[a-z]{2}-[a-z]{2}$",
            @"^[a-z][a-z]$"
        }
    };

    static internal DetectionPattern InstallDirPattern = new("InstallDir")
    {
        Type = TypeDetection.Install,

        RequiredItems = new()
        {
            @"(bin\d*?)|(win\d*?)",
        },
        OptionalItems = new()
        {
            "settings",
            "log",
            "config",
            "report",
            "(setup)|(instal)",
        },

        //NamePatterns = new() { @"\\([^\\]+?)(?=\s+\d+)" },
        //DomenPatterns = new() { @"\\([^\\]+?)\." },
        //BranchPatterns = new() { @"\.([^_]+)(?=_\d+)" },
        //VersionPattern = @"(\d+(?:\.\d+)*)"
    };

    static internal DetectionPattern CompiledDirPattern = new("CompiledDir")
    {
        Type = TypeDetection.Install,

        RequiredItems = new()
        {
            @"(bin\d*?)|(win\d*?)",
        },
        AnyRequiredItems = new()
        {
            "lib",
            "include",
        }
    };

    static internal DetectionPattern SDKPattern = new("SDK")
    {
        Type = TypeDetection.SDK,

        RequiredRoot = "sdk",

        RequiredItems = new()
        {
            @"bin\d*?",
        },
        AnyRequiredItems = new()
        {
            "lib",
            "include",
        }
    };

    static internal DetectionPattern LibSteamPattern = new("Library Steam")
    {
        Type = TypeDetection.Install,

        RequiredItems = new()
        {
            @"steam_api\d+\d+\.dll",
        },
        AnyRequiredItems = new()
        {
            @"bin\d*?",
            "engine",
        }
    };

    static internal DetectionPattern LibEGSPattern = new("Library EGS")
    {
        Type = TypeDetection.Install,

        RequiredRoot = "game",

        RequiredItems = new()
        {
            @".egstore",
        },
        AnyRequiredItems = new()
        {
            @"bin\d*?",
            "engine",
            "launcher",
            "movies",
        }
    };

    static internal DetectionPattern GamePattern = new("Game")
    {
        Type = TypeDetection.Install,

        RequiredRoot = "game",

        AnyRequiredItems = new()
        {
            @"steam_api\d+\d+\.dll",
            @"bin\d*?",
            "engine",
            "userdata",
            "launcher",
            "movies",
        }
    };

    static internal DetectionPattern VersionDetector = new()
    {
        Type = TypeDetection.Version,
        AnyRequiredItems = new() { @"(\d+(?:\.\d+)*)" }
    };

    static internal DetectionPattern BranchDetector = new()
    {
        Type = TypeDetection.Branch,
        AnyRequiredItems = new()
        {
            "branch", "stable", "demo", "preview", "insider", "alfa", "beta", "latest", "release", "dev", "test"
        },
    };

}