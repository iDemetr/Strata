using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ConsoleApp1.SystemWatcher.Scaners.Factory;

internal record struct DetectionPattern(string PatternIdentifier)
{
    /// <summary>
    /// Идентификатор паттерна
    /// </summary>
    internal string PatternIdentifier { get; init; } = PatternIdentifier;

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
    /// Опциональные компоненты для детекции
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
    static internal DetectionPattern WinStorePattern = new()
    {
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

        PatternIdentifier = "Windows Store",
        NamePatterns = new() { @"\.([^\\_]+?)(?=_\d+(?:\.\d+)+_)" },
        DomenPatterns = new() { @"\\([^\\]+?)\." },
        BranchPatterns = new() { @"\.([^_]+)(?=_\d+)" },
        VersionPattern = @"(\d+(?:\.\d+)*)"
    };

    static internal DetectionPattern PackagePattern = new("Package")
    {
        AnyRequiredItems = new()
        {
            @"package",
            @"pack$",
            @"\.cat",
            @"\.inf",
            @"nuget",
        },
    };

    static internal DetectionPattern ExecutersPattern = new("Executers")
    {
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
        RequiredItems = new()
        {
            "update",
        },
    };

    static internal DetectionPattern UninstallerPattern = new("Uninstaller")
    {
        RequiredItems = new()
        {
            "(unis)|(uninstal)",
        },
    };

    static internal DetectionPattern BinaryDirPattern = new("Binary")
    {
        RequiredItems = new()
        {
            @"\.dll",
        },
        AnyRequiredItems = new()
        { 
            @"lib",
            @"include",
        }
    };

    static internal DetectionPattern DataDirPattern = new("DataDir")
    {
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
        RequiredItems = new()
        {
            @"^bin\d*?",
        },
        OptionalItems = new()
        {
            "settings",
            "log",
            "config",
            "report",
            "(setup)|(.nstal)",
        },

        NamePatterns = new() { @"\\([^\\]+?)(?=\s+\d+)" },
        //DomenPatterns = new() { @"\\([^\\]+?)\." },
        //BranchPatterns = new() { @"\.([^_]+)(?=_\d+)" },
        //VersionPattern = @"(\d+(?:\.\d+)*)"
    };

    static internal DetectionPattern CompiledDirPattern = new("CompiledDir")
    {
        RequiredItems = new()
        {
            @"^bin\d*?",
        },
        AnyRequiredItems = new()
        {
            "lib",
            "include",
        },
        //OptionalItems = new()
        //{
        //    "settings",
        //    "log",
        //    "config",
        //    "reports",
        //    "setup.*|.nstal.*",
        //},

        NamePatterns = new() { @"\\([^\\]+?)(?=\s+\d+)" },
        //DomenPatterns = new() { @"\\([^\\]+?)\." },
        //BranchPatterns = new() { @"\.([^_]+)(?=_\d+)" },
        //VersionPattern = @"(\d+(?:\.\d+)*)"
    };

    static internal DetectionPattern LibSteamPattern = new()
    {
        RequiredItems = new()
        {
            @"steam_api\d+\d+\.dll",
        },
        AnyRequiredItems = new()
        {
            @".*data",
            @"^bin\d*?",
            "engine",
            "resources",
            "license",
            "local|localization",
            @"^[a-z]{2}-[a-z]{2}$",
            @"^[a-z][a-z]$"
        }
    };

    static internal DetectionPattern LibEGSPattern = new()
    {
        RequiredItems = new()
        {
            @".egstore",
        },
        AnyRequiredItems = new()
        {
            @".*data",
            @"^bin\d*?",
            "engine",
            "resources",
            "license",
            "local|localization",
            @"^[a-z]{2}-[a-z]{2}$",
            @"^[a-z][a-z]$"
        }
    };

    static internal DetectionPattern GamePattern = new()
    {
        AnyRequiredItems = new()
        {
            @"steam_api\d+\d+\.dll",
            @".*data",
            @"^bin\d*?",
            "engine",
            "resources",
            "license",
            "local|localization",
            @"^[a-z]{2}-[a-z]{2}$",
            @"^[a-z][a-z]$"
        }
    };

    static internal DetectionPattern DataPattern = new()
    {

    };

    static internal DetectionPattern BrowserPattern = new()
    {

    };
}