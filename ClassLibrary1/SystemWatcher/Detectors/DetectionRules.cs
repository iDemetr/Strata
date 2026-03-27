
using CORE.Helpers;
using CORE.SystemWatcher.Interfaces;
using CORE.SystemWatcher.Detectors.Rules;

namespace CORE.SystemWatcher.Detectors
{
    internal static class DetectionRules
    {

        // TODO: Добавить парсер и две коллекции метчей : с Helpers.GetFileNamePattern и без !!!

        // ---------------------------------------------------------------------------------------------------------------------------

        internal static RuleNodeBase HasBin             = new RequireAnyRegex(@"bin\d*", @"win(?:32|64|-x32|-x64)") { Weight = 2 };

        internal static RuleNodeBase HasBinary          = new HasExtensionRule(".dll", minCount: 2);

        internal static RuleNodeBase HasLib             = new RequireAnyRegex("lib", "include") { Weight = 2 };

        internal static RuleNodeBase HasInstall         = new RequireAnyRegex("setup", "(?<!un)instal") { Weight = 2 };

        internal static RuleNodeBase HasUninstall       = new RequireAnyRegex("unins(?:tal)") { Weight = 2 };

        internal static RuleNodeBase HasUpdater         = new RequireAnyRegex("update") { Weight = 2 };

        internal static RuleNodeBase HasExecution       = new RequireAnyRegex(@"\.exe", @"\.msi", @"\.bat", @"\.ps1");

        internal static RuleNodeBase HasLicence         = new RequireAnyRegex("LICENSE");

        internal static RuleNodeBase HasData            = new RequireAnyRegex("(?<!app)data");

        internal static RuleNodeBase HasJunk            = new RequireAnyRegex("log", "report", "cache", "crash", "dump");

        internal static RuleNodeBase HasConfig          = new RequireAnyRegex("config", "manifest", "settings", @"\.yaml", @"\.json", @"(?!^desktop\.ini).*\.ini");
        
        internal static RuleNodeBase HasSave            = new RequireAnyRegex("save");

        internal static RuleNodeBase HasModes           = new RequireAnyRegex("mode");

        internal static RuleNodeBase HasLocalization    = new RequireAnyRegex("locals", "lang", "localization", @"^[a-z]{2}-[a-z]{2}$", @"^[a-z]{2}$");

        // ---------------------------------------------------------------------------------------------------------------------------

        internal static EntityRules DetectorWindowsApp = new("WindowsStoreApp", TypeDetection.Application, 100,
                new NotRule(new RootRegex("_neutral_")),
                new RequireRegex(@"AppxSignature\.", @"AppxBlockMap\.") { Weight = 6},
                //new RequireAnyRegex(6, patterns: [@"\.exe", "^app$", @"\.app\.", @"\\.([^.\\]+)[^\\]*\\\1(?:$|\\)"]),
                new RequireAnyRegex(@"AppxManifest\.", @"AppxMetadata\.") { Weight = 5}
            )
        { Threshold = 1 };

        internal static EntityRules DetectorSteamGame = new("SteamGame", TypeDetection.Installation, 90,
                new PathRegex(@"steamapps\common") { Weight = 2}
            //new RequireRegex(20, patterns: @"steam_api\d*\.dll"),
            //new OptionalRegex(1, patterns: [@"bin\d*", @"engine"])
            )
        { Threshold = 0.8 };

        internal static EntityRules DetectorEGSGame = new("EpicGame", TypeDetection.Installation, 90,
                new RequireRegex(@"egstore") { Weight = 3 },
                new OrRule(
                    HasBin,
                    new OptionalRegex("engine", "runtime", "launcher", "movies")
                )
            )
        { Threshold = 0.75 };

        internal static EntityRules DetectorGame = new("GenericGame", TypeDetection.Installation, 80,
                new OrRule(
                    HasBin,
                    HasBinary,
                    new RegexRule(@"^(?!.*(?:unins\w*)\.exe$).*\.exe$"),
                    new RegexRule("launcher"),
                    HasLocalization,
                    HasUninstall
                ),
                new OptionalRule(
                    new OptionalRegex("userdata", @"steam_api\d*\.dll", @"steam\.txt") { Weight = 2},
                    new OptionalRegex("retail", "data", "core", "patch"),
                    new OptionalRegex("unity", "D3D12", "GameAssembly", "player", "music", "audio", "movies", "MonoBleedingEdge") { Weight = 3},
                    new OptionalRegex("game", "dlc", "mods", "animations", "reshade", "shader", "plugins", "maps", "sounds", "engine", "textures") { Weight = 3}
                )
                { Weight = 2}
            )
        { Threshold = 0.6 };

        internal static EntityRules DetectorInstallDir = new("InstallDir", TypeDetection.Installation, 75,
                new OrRule(
                    new OptionalRule([HasLicence, HasConfig, HasInstall, HasUpdater, HasUninstall, HasBinary]),
                    new AndRule(HasBinary, HasExecution),
                    new AndRule(HasBin, HasLib),
                    HasBin
                )
            )
        { Threshold = 0.65 };

        internal static EntityRules DetectorPortableApp = new("PortableApp", TypeDetection.Application, 40, 
                new OrRule(HasData, HasJunk, HasLicence, HasConfig, HasInstall, HasUpdater, HasUninstall, HasBinary, HasLib) { Weight = 2 },
                HasExecution
            );

        internal static EntityRules DetectorSingleApp = new("SingleApp", TypeDetection.Application, 30,
                new RootRule(HasExecution)
            );

        // ---------------------------------------------------------------------------------------------------------------------------

        internal static EntityRules DetectorSDK = new("SDK", TypeDetection.SDK, 70,
                new RootRegex(RXHelpers.GetFileNamePattern("sdk.*\\$")) { Weight = 2 },
                new OptionalRule(HasBin, HasLib) { Weight = 2 }
            )
        { Threshold = 0.8 };

        internal static EntityRules DetectorUpdater = new("Updater", TypeDetection.Updaters, 67,
                new RootRule(HasUpdater),                       // Содержит *update*
                new OrRule(
                    new NotRule(new HasExtensionRule(".*")),    // Это либо папка
                    HasExecution                                // Либо исполняемый файл
                )
            );

        internal static EntityRules DetectorInstaller = new("Installer", TypeDetection.Installer, 65,
                new RootRule(HasInstall),
                new OrRule(
                    new NotRule(new HasExtensionRule(".*")),    // Это либо папка
                    HasExecution                                // Либо исполняемый файл
                )
            );

        internal static EntityRules DetectorUninstaller = new("Uninstaller", TypeDetection.Uninstaller, 66,
                new RootRule(HasUninstall),
                new OrRule(
                    new NotRule(new HasExtensionRule(".*")),    // Это либо папка
                    HasExecution                                // Либо исполняемый файл
                )
            );

        internal static EntityRules DetectorJunk = new("Junk", TypeDetection.Logs, 55, new RootRule(HasJunk));
        internal static EntityRules DetectorConfig = new("Config", TypeDetection.Config, 55, new RootRule(HasConfig));

        internal static EntityRules DetectorSaves = new("Saves", TypeDetection.Data, 55, new RootRule(HasSave));
        internal static EntityRules DetectorMods = new("Mods", TypeDetection.Data, 55, new RootRule(HasModes));

        internal static EntityRules DetectorData = new("DataDir", TypeDetection.Data, 50,
                new OrRule(
                    new RootRegex(@"resources") {Weight = 1.5},
                    new RootRule(HasData),
                    new RootRule(HasLicence),
                    new RootRule(HasLocalization)
                )
            )
        { Threshold = 0.5 };

        internal static EntityRules DetectorExecutables = new("Executables", TypeDetection.Executers, 10, new RootRule(HasExecution));

        // ---------------------------------------------------------------------------------------------------------------------------

        internal static EntityRules DetectorBranch = new("Branch", TypeDetection.Branch, 10,
               new RequireAnyRegex(
                   "branch", "stable", "demo", "preview", "insider", "alfa", "beta", 
                   "lts", "latest", "release", "dev", "test"
                   )
            );

        internal static EntityRules DetectorArch = new("Arch", TypeDetection.Arch, 10,
               new RequireAnyRegex("x64", "x86", "arm64", "arm", "amd64")
            );

    }

    // ---------------------------------------------------------------------------------------------------------------------------

}
