
using ConsoleApp1.SystemWatcher.Interfaces;
using ConsoleApp1.SystemWatcher.Detectors.Rules;

namespace ConsoleApp1.SystemWatcher.Detectors
{
    internal static class DetectionRules
    {

// ---------------------------------------------------------------------------------------------------------------------------

        internal static RuleNodeBase HasBin = new RequireAnyRegex(2,
            patterns: [
                Helpers.GetFileNamePattern(@"bin\d*"),
                Helpers.GetFileNamePattern(@"win(?:32|64|-x32|-x64)")
            ]);

        internal static RuleNodeBase HasBinary = new HasExtensionRule(".dll", minCount: 3);

        internal static RuleNodeBase HasLib = new RequireAnyRegex(2,
            patterns: [
                Helpers.GetFileNamePattern("lib"), 
                Helpers.GetFileNamePattern("include")
            ]);

        internal static RuleNodeBase HasInstall = new RequireAnyRegex(2,
            patterns: [
                Helpers.GetFileNamePattern("setup"), 
                Helpers.GetFileNamePattern("(?<!un)instal")
            ]);

        internal static RuleNodeBase HasUninstall = new RequireAnyRegex(2,
            patterns: [Helpers.GetFileNamePattern("unins(?:tal)")]);

        internal static RuleNodeBase HasUpdater = new RequireAnyRegex(2,
            patterns: [Helpers.GetFileNamePattern("update")]);

        internal static RuleNodeBase HasExecution = new RequireAnyRegex(
            patterns: [@"\.exe", @"\.msi", @"\.bat", @"\.ps1"]);

        internal static RuleNodeBase HasLicence = new RequireAnyRegex(
            patterns: [Helpers.GetFileNamePattern("LICENSE")]);

        internal static RuleNodeBase RuleJunk = new RequireAnyRegex(
            patterns: [
                Helpers.GetFileNamePattern("log"), 
                Helpers.GetFileNamePattern("report")
            ]);

        internal static RuleNodeBase HasConfig = new RequireAnyRegex(
            patterns: [
                Helpers.GetFileNamePattern("config"), 
                Helpers.GetFileNamePattern("settings"),
                Helpers.GetFileNamePattern(@"\.yaml"),
                Helpers.GetFileNamePattern(@"\.json"),
                Helpers.GetFileNamePattern(@"(?!^desktop\.ini).*\.ini")
            ]);

        internal static RuleNodeBase HasLocalization = new RequireAnyRegex(
            patterns: [
                "locals", "lang", "localization", 
                @"^[a-z]{2}-[a-z]{2}$", @"^[a-z]{2}$"
            ]);

// ---------------------------------------------------------------------------------------------------------------------------

        internal static EntityRules DetectorWindowsApp = new("WindowsStoreApp", TypeDetection.Application, 100, 1,
                new RequireRegex(6, patterns: [@"AppxSignature\.", @"AppxBlockMap\."]),
                new RequireAnyRegex(6, patterns: [@"\.exe", "^app$", @"\.app\."]),
                new RequireAnyRegex(5, patterns: [@"AppxManifest\.", @"AppxMetadata\."])
            );

        internal static EntityRules DetectorSteamGame = new("SteamGame", TypeDetection.Installation, 90, 0.8,
                new RootPathRegex(@"steamapps\common", 2)
            //new RequireRegex(20, patterns: @"steam_api\d*\.dll"),
            //new OptionalRegex(1, patterns: [@"bin\d*", @"engine"])
            );

        internal static EntityRules DetectorEGSGame = new("EpicGame", TypeDetection.Installation, 85, 0.75,
                //new RootPathRegex(@"\game\?", 1.5),
                new RequireRegex(3, patterns: @"egstore"),
                new OrRule(1, rules: [
                    HasBin,
                    new OptionalRegex(1, patterns: ["engine", "runtime", "launcher", "movies"])
                ])
            );

        internal static EntityRules DetectorGame = new("GenericGame", TypeDetection.Installation, 80, 0.6,
                //new RootPathRegex(@"\game\?", 1.5),
                new OrRule(1, rules: [
                    HasBin,
                    HasBinary,
                    new RegexRule(@"^(?!.*(?:unins\w*)\.exe$).*\.exe$"),
                    new RegexRule("launcher"),
                    HasLocalization,
                    HasUninstall
                ]),
                new OptionalRule(2, rules: [
                    new OptionalRegex(2, patterns: ["userdata", @"steam_api\d*\.dll", @"steam\.txt"]),
                    new OptionalRegex(1, patterns: ["retail", "data", "core", "patch"]),
                    new OptionalRegex(3, patterns: ["unity", "D3D12", "GameAssembly", "player", "music", "audio", "movies", "MonoBleedingEdge"]),
                    new OptionalRegex(3, patterns: ["game", "dlc", "mods", "animations", "reshade", "shader", "plugins", "maps", "sounds", "engine", "textures"])
                ])
            );

        internal static EntityRules DetectorInstallDir = new("InstallDir", TypeDetection.Installation, 60, 0.65,
                new OrRule(rules: [
                    new OptionalRule(rules: [HasLicence, HasConfig, HasInstall, HasUpdater, HasUninstall, HasBinary]),
                    new AndRule(rules: [HasBinary, HasExecution]),
                    new AndRule(rules: [HasBin, HasLib]),
                    HasBin,
                ])
            );

        internal static EntityRules DetectorApplication = new("Application", TypeDetection.Application, 40, rules: [
                //new OrRule(2, rules: [RuleJunk, HasLicence, HasConfig, HasInstall, HasUpdater, HasUninstall, HasBinary, HasLib]),
                HasExecution
            ]);

        // ---------------------------------------------------------------------------------------------------------------------------

        internal static EntityRules DetectorUpdater = new("Updater", TypeDetection.Updaters, 55, rules: [
                new RootRule(rules: HasUpdater),                // Содержит *update*
                new OrRule(rules:[
                    new NotRule(new HasExtensionRule(".*")),    // Это либо папка
                    HasExecution                                // Либо исполняемый файл
                ])
            ]);

        internal static EntityRules DetectorInstaller = new("Installer", TypeDetection.Installer, 55, rules: [
                new RootRule(rules: HasInstall),
                new OrRule(rules: [
                    new NotRule(new HasExtensionRule(".*")),    // Это либо папка
                    HasExecution                                // Либо исполняемый файл
                ])
            ]);

        internal static EntityRules DetectorUninstaller = new("Uninstaller", TypeDetection.Uninstaller, 55, rules: [
                new RootRule(rules: HasUninstall),
                new OrRule(rules: [
                    new NotRule(new HasExtensionRule(".*")),    // Это либо папка
                    HasExecution                                // Либо исполняемый файл
                ])
            ]);

        internal static EntityRules DetectorSDK = new("SDK", TypeDetection.SDK, 60, 0.8,
                new RootPathRegex(Helpers.GetFileNamePattern("sdk.*\\$"), 2),
                new OptionalRule(2, rules: [HasBin, HasLib])
            );

        internal static EntityRules DetectorData = new("DataDir", TypeDetection.Data, 50, 0.5,
                new OrRule(rules: [
                    new RequireAnyRegex(1.5, patterns: [@"data", @"resources", @"license",]),
                    HasLocalization,
                    HasConfig
                ]));

        internal static EntityRules DetectorExecutables = new("Executables", TypeDetection.Executers, 10, rules:
                HasExecution);

        // ---------------------------------------------------------------------------------------------------------------------------

        internal static EntityRules DetectorBranch = new("Branch", TypeDetection.Branch, 10, rules: [
               new RequireAnyRegex(patterns:[
                   "branch", "stable", "demo", "preview", "insider", "alfa", "beta", 
                   "lts", "latest", "release", "dev", "test"
                   ])
            ]);

        internal static EntityRules DetectorArch = new("Arch", TypeDetection.Arch, 10, rules: [
               new RequireAnyRegex(patterns:[ "x64", "x86", "arm64", "arm", "amd64" ])
            ]);

    }

// ---------------------------------------------------------------------------------------------------------------------------

}
