using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CORE.Plugins.Configuration;
using CORE.Modules;
using CORE.Library;
using CORE.Logic.Detectors;
using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class PluginSettingsTests
{
    [Fact]
    public void StartupLoadsLocalRulesOnlyWhenPresentAndLeavesDefaultsIntact()
    {
        using var fixture = new ConfinedFixture();
        var defaults = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json"));
        Assert.Throws<FileNotFoundException>(() => PluginSettings.Load(fixture.Root));
        fixture.Write("defaults.json", defaults);
        var original = PluginSettings.Load(fixture.Root);
        var json = """{"version":1,"launchRanking":{"launcherSuffixes":["Fiction-Hub"]}}""";
        fixture.Write("additions.json", [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(json)]);
        var loaded = PluginSettings.Load(fixture.Root);
        Assert.Equal(original.LaunchRanking.LauncherSuffixes.Append("FICTIONHUB"), loaded.LaunchRanking.LauncherSuffixes);
        Assert.Equal(defaults, File.ReadAllBytes(fixture.PathFor("defaults.json")));
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("oversized")]
    [InlineData("directory")]
    public void InvalidLocalFileCannotSilentlyDisableCustomRules(string kind)
    {
        using var fixture = new ConfinedFixture();
        fixture.Write("defaults.json", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json")));
        if (kind == "directory") fixture.DirectoryAt("additions.json");
        else fixture.Write("additions.json", kind == "empty" ? [] : new byte[256 * 1024 + 1]);
        Assert.Throws<InvalidDataException>(() => PluginSettings.Load(fixture.Root));
    }

    [Fact]
    public void BundledRegistriesKeepTheirSettingsSeparateAcrossPublicCalls()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("collection");
        fixture.DirectoryAt("collection/Example");
        fixture.DirectoryAt("collection/Example/Payload");
        fixture.Write("collection/Example/Payload/Example.exe", []);
        fixture.Write("collection/Example/Payload/Game.dll", []);
        fixture.Write("collection/Example/one.plug", []);
        fixture.DirectoryAt("collection/DefaultProduct");
        fixture.Write("collection/DefaultProduct/DefaultProduct.exe", []);
        fixture.Write("collection/DefaultProduct/UnityPlayer.dll", []);
        fixture.DirectoryAt("collection/customcache");
        fixture.DirectoryAt("collection/cache");

        var doc = Document();
        doc["recognition"]!["binaryDirectories"] = JsonNode.Parse("""["Payload"]""");
        doc["folders"]!["cache"] = JsonNode.Parse("""["customcache"]""");
        doc["profiles"]![0]!["folderPattern"] = "^customcache$";
        doc["artifactRules"]![0]!["folder"] = "Example";
        var custom = ModuleRegistry.CreateBundledFromSettings(Encoding.UTF8.GetBytes(doc.ToJsonString()));
        var defaults = ModuleRegistry.CreateBundled();
        var root = fixture.PathFor("collection");
        var example = fixture.PathFor("collection/Example");
        var defaultProduct = fixture.PathFor("collection/DefaultProduct");
        var customCache = fixture.PathFor("collection/customcache");
        var defaultCache = fixture.PathFor("collection/cache");
        var index = PathIndex.Refresh(fixture.FileAt("index.json"), [root]);
        var payload = fixture.PathFor("collection/Example/Payload");

        // Repeat in both orders to catch shared mutable settings and static caches.
        foreach (var registry in new[] { custom, defaults, defaults, custom })
        {
            var isCustom = ReferenceEquals(registry, custom);
            var browse = ApplicationDiscovery.Browse([root], registry);
            var exampleEntry = Assert.Single(browse.Entries, e => e.Path == example);
            var defaultEntry = Assert.Single(browse.Entries, e => e.Path == defaultProduct);
            Assert.Equal(isCustom, exampleEntry.Type == TypeEntity.Game);
            Assert.Equal(!isCustom, defaultEntry.Type == TypeEntity.Game);
            Assert.Equal(isCustom, exampleEntry.LaunchCandidates.Contains(
                fixture.PathFor("collection/Example/Payload/Example.exe")));
            Assert.Equal(isCustom, browse.Artifacts.Any(a =>
                a.Path == fixture.PathFor("collection/Example/one.plug") &&
                a.Kind == DiscoveredArtifactKind.Plugin));

            var customReport = FolderInspector.Inspect(customCache, modules: registry);
            var defaultReport = FolderInspector.Inspect(defaultCache, modules: registry);
            Assert.Equal(isCustom, customReport.Candidates.Any(c => c.Detector == "Cache"));
            Assert.Equal(!isCustom, defaultReport.Candidates.Any(c => c.Detector == "Cache"));
            Assert.Equal(isCustom, registry.Suggest(customCache).Any(s => s.ModuleId == ModuleRegistry.CacheModule));
            Assert.Equal(!isCustom, registry.Suggest(defaultCache).Any(s => s.ModuleId == ModuleRegistry.CacheModule));

            var instances = registry.BuildIndexedCards(index).Cards.SelectMany(c => c.Instances).ToArray();
            bool HasMarker(string path) => instances.Where(i => i.Path == path)
                .SelectMany(i => i.Evidence).Any(e => e.Detail == "IndependentProductMarker");
            Assert.Equal(isCustom, HasMarker(payload));
            Assert.Equal(!isCustom, HasMarker(defaultProduct));
        }
    }

    [Fact]
    public void InvalidPublicSettingsDoNotChangeDefaultRegistrySettings()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("cache");
        var cache = fixture.PathFor("cache");
        var existing = ModuleRegistry.CreateBundled();
        Assert.Single(existing.Suggest(cache));

        var invalid = Document();
        invalid["version"] = 2;
        Assert.Throws<InvalidDataException>(() =>
            ModuleRegistry.CreateBundledFromSettings(Encoding.UTF8.GetBytes(invalid.ToJsonString())));
        Assert.Throws<InvalidDataException>(() =>
            ModuleRegistry.CreateBundledFromSettings(Encoding.UTF8.GetBytes("{")));
        Assert.Throws<ArgumentNullException>(() => ModuleRegistry.CreateBundledFromSettings(null!));

        Assert.Single(existing.Suggest(cache));
        Assert.Single(ModuleRegistry.CreateBundled().Suggest(cache));
    }

    private static JsonObject Document()
    {
        var definitions = new JsonObject();
        foreach (var key in LegacyRuleCompiler.Required)
            definitions[key] = key.StartsWith("Has", StringComparison.Ordinal)
                ? JsonSerializer.SerializeToNode(new { kind = "RequireAnyRegex", args = new[] { "example" } })
                : JsonSerializer.SerializeToNode(new
                {
                    kind = "EntityRules",
                    args = new object[] { key, new { @ref = "TypeDetection.Application" }, 1,
                        new { @ref = "HasBin" } }
                });
        var doc = JsonNode.Parse("""
            {
              "version": 1,
              "launchRanking": { "architectureSuffixes": ["X64"], "supportSuffixes": ["HELPER"],
                "technicalNames": ["SERVICE"], "utilitySuffixes": ["CLI"],
                "interfaceSuffixes": ["UI"], "shellSuffixes": ["CMD"], "launcherSuffixes": ["LAUNCHER"] },
              "maintenancePairs": [{ "uninstall": "uninstall", "setup": "setup" }],
              "executablePatterns": { "utility": "^utility$", "uninstaller": "^uninstaller$",
                "uninstallerPrefix": "^uninst", "embeddedUninstall": "uninstall",
                "separatedUninstall": "[._ -]uninstall(?:[._ -]|$)",
                "bareUninstall": "^bare$", "version": "^version$", "shipping": "^shipping$",
                "productVersionSuffix": "-build[0-9]+$",
                "updater": "^updater$", "auxiliary": "^auxiliary$", "sourceMaintenance": "^maintenance$" },
              "recognition": { "gameMarkers": ["Game.dll"], "platformApis": ["Platform.dll"],
                "technicalDirectories": ["Technical"], "architectures": ["arch64"],
                "productFolderSuffixes": ["portable"],
                "binaryDirectories": ["bin"], "interfaceDirectories": ["ui"],
                "supportDirectories": ["Support"] },
              "scan": { "maxScanDepth": 2, "maxDataScanDepth": 1, "maxAppIndexerDepth": 4,
                "appLazyIndexerDepth": 3, "indexerBlacklist": ["cache"] },
              "environment": {
                "systemDrive": ["Drive"], "systemRoot": ["Root"], "appData": ["Data"],
                "user": ["User"], "home": ["Home"], "programData": ["Shared"],
                "programFiles": ["Programs", "Programs32"], "commonFiles": ["Common", "Common32"],
                "temp": ["Temp"]
              },
              "folders": { "containers": ["Apps"], "excluded": ["Private"], "support": ["Support"],
                "cache": ["Cache"], "plugin": ["Plugins"], "artifact": ["Extensions"] },
              "artifacts": { "packageExtensions": [".pkg"], "nugetExtensions": [".nuget"],
                "pluginExtensions": [".plug"], "packageFiles": ["a.xml", "b.xml"],
                "extensionManifest": "manifest.xml", "extensionContentTypes": "types.xml",
                "assemblyExtension": ".dll" },
              "profiles": [{ "id": "Cache", "type": "Cache", "role": "Cache",
                "folderPattern": "^cache$", "filePattern": "cache$" }],
              "applicationRules": [{ "id": "app", "folder": "Example", "file": "*.exe",
                "role": "Application", "owner": null }],
              "artifactRules": [{ "id": "plugin", "folder": "Plugins", "file": "*.plug", "kind": "Plugin" }]
            }
            """)!.AsObject();
        doc["legacyDetectors"] = definitions;
        doc["storageRoles"] = JsonNode.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "Plugins", "Configuration", "defaults.json")))!["storageRoles"]!.DeepClone();
        return doc;
    }

    private static PluginSettings Parse(JsonObject doc) => PluginSettings.Parse(Encoding.UTF8.GetBytes(doc.ToJsonString()));

    [Fact]
    public void ReadsValidatedDeclarativeRules()
    {
        var settings = Parse(Document());
        Assert.Contains("apps", (IEnumerable<string>)settings.Folders.Containers, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Example", Assert.Single(settings.ApplicationRules).Folder);
        Assert.Equal(CORE.Library.DiscoveredArtifactKind.Plugin, Assert.Single(settings.ArtifactRules).Kind);
    }

    [Fact]
    public void ReadsImmutableRecognitionNamesCaseInsensitively()
    {
        var recognition = Parse(Document()).Recognition;
        Assert.Contains("game.dll", (IReadOnlySet<string>)recognition.GameMarkers);
        Assert.Contains("platform.dll", (IReadOnlySet<string>)recognition.PlatformApis);
        Assert.Contains("technical", (IReadOnlySet<string>)recognition.TechnicalDirectories);
        Assert.Contains("ARCH64", (IReadOnlySet<string>)recognition.Architectures);
        Assert.Contains("BIN", (IReadOnlySet<string>)recognition.BinaryDirectories);
        Assert.Contains("UI", (IReadOnlySet<string>)recognition.InterfaceDirectories);
        Assert.Contains("support", (IReadOnlySet<string>)recognition.SupportDirectories);
    }

    [Theory]
    [InlineData("gameMarkers")]
    [InlineData("platformApis")]
    [InlineData("technicalDirectories")]
    [InlineData("architectures")]
    [InlineData("binaryDirectories")]
    [InlineData("interfaceDirectories")]
    [InlineData("supportDirectories")]
    public void RejectsMissingEmptyDuplicateAndPathRecognitionNames(string field)
    {
        var missing = Document();
        missing["recognition"]!.AsObject().Remove(field);
        Assert.Throws<InvalidDataException>(() => Parse(missing));
        foreach (var values in new[] { "[]", "[\"Example\",\"example\"]", "[\"../Example\"]" })
        {
            var doc = Document();
            doc["recognition"]![field] = JsonNode.Parse(values);
            Assert.Throws<InvalidDataException>(() => Parse(doc));
        }
    }

    [Fact]
    public void RejectsMissingRecognitionSettings()
    {
        var doc = Document();
        doc.AsObject().Remove("recognition");
        Assert.Throws<InvalidDataException>(() => Parse(doc));
    }

    [Fact]
    public void InstallerCandidatesAreOptionalAndCanBeDisabled()
    {
        var doc = Document();
        Assert.False(Parse(doc).InstallerCandidates.Matches("setup"));
        doc["installerCandidates"] = JsonNode.Parse("""{"nameSubstrings":[],"exactNames":[]}""");
        var settings = Parse(doc).InstallerCandidates;
        Assert.False(settings.Matches("setup"));
        Assert.False(settings.Matches("msiexec"));
    }

    [Fact]
    public void InstallerCandidatesMatchConfiguredNamesWithoutAuthorizingLaunches()
    {
        var doc = Document();
        doc["installerCandidates"] = JsonNode.Parse("""
            {"nameSubstrings":["setup","install"],"exactNames":["msiexec"]}
            """);
        var settings = Parse(doc).InstallerCandidates;
        Assert.True(settings.Matches("FictionSetup"));
        Assert.True(settings.Matches("FictionINSTALL"));
        Assert.True(settings.Matches("MSIEXEC"));
        Assert.False(settings.Matches("msiexecHelper"));
        Assert.False(settings.Matches("FictionPlayer"));
    }

    [Fact]
    public void ShippedInstallerCandidateNamesPreserveDefaults()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json");
        var settings = PluginSettings.Parse(File.ReadAllBytes(path)).InstallerCandidates;
        Assert.True(settings.Matches("FictionSetup"));
        Assert.True(settings.Matches("FictionInstall"));
        Assert.True(settings.Matches("MSIEXEC"));
        Assert.False(settings.Matches("msiexecHelper"));
    }

    [Theory]
    [InlineData("""{"nameSubstrings":[""],"exactNames":[]}""")]
    [InlineData("""{"nameSubstrings":["setup","SETUP"],"exactNames":[]}""")]
    [InlineData("""{"nameSubstrings":[],"exactNames":["../setup"]}""")]
    [InlineData("""{"nameSubstrings":[],"exactNames":[" msiexec"]}""")]
    [InlineData("""{"nameSubstrings":[]}""")]
    [InlineData("""{"nameSubstrings":[],"exactNames":[],"launch":true}""")]
    public void RejectsInvalidInstallerCandidateNames(string json)
    {
        var doc = Document();
        doc["installerCandidates"] = JsonNode.Parse(json);
        Assert.Throws<InvalidDataException>(() => Parse(doc));
    }

    [Fact]
    public void NormalizesTechnicalDirectoriesBeforeStoring()
    {
        var doc = Document();
        doc["recognition"]!["technicalDirectories"] = JsonNode.Parse("""["node_modules", "SDK-Tools"]""");
        var names = Parse(doc).Recognition.TechnicalDirectories;
        Assert.Contains("NODEMODULES", (IReadOnlySet<string>)names);
        Assert.Contains("SDKTOOLS", (IReadOnlySet<string>)names);
        Assert.Equal(2, names.Count);
    }

    [Theory]
    [InlineData("""["node_modules", "node-modules"]""")]
    [InlineData("""["_-."]""")]
    public void RejectsEmptyOrDuplicateNormalizedTechnicalNames(string values)
    {
        var doc = Document();
        doc["recognition"]!["technicalDirectories"] = JsonNode.Parse(values);
        Assert.Throws<InvalidDataException>(() => Parse(doc));
    }

    [Fact]
    public void ShippedSettingsRegisterConfiguredApplicationRules()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json");
        var document = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        document["applicationRules"]!.AsArray().Add(JsonSerializer.SerializeToNode(new
        {
            id = "fictional-app",
            folder = "Example",
            file = "Example*.exe",
            role = "Application",
            owner = "Example"
        }));
        var registry = ModuleRegistry.CreateBundled(Parse(document));
        var folder = Path.Combine("fictional", "Example");
        var match = registry.InspectFolder(new FolderObservation(folder, ["Example.exe"]), null);
        var hint = Assert.Single(match.PackHints);
        Assert.Equal("fictional-app", hint.RuleId);
        Assert.Equal("Example", hint.Owner);

        var nearMiss = registry.InspectFolder(new FolderObservation(folder, ["Other.exe"]), null);
        Assert.Empty(nearMiss.PackHints);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("unknown")]
    [InlineData("pattern")]
    [InlineData("path")]
    [InlineData("cycle")]
    [InlineData("depth")]
    [InlineData("root")]
    [InlineData("rootType")]
    public void RejectsInvalidSettings(string caseName)
    {
        var doc = Document();
        switch (caseName)
        {
            case "version": doc["version"] = 2; break;
            case "unknown": doc["command"] = "run"; break;
            case "pattern": doc["profiles"]![0]!["folderPattern"] = "["; break;
            case "path": doc["artifactRules"]![0]!["file"] = "../*.plug"; break;
            case "cycle":
                doc["legacyDetectors"]!["HasBin"] = JsonSerializer.SerializeToNode(new { @ref = "HasBin" });
                break;
            case "depth": doc["scan"]!.AsObject().Remove("maxScanDepth"); break;
            case "root": doc["legacyScanRoots"] = JsonNode.Parse("""[{"type":"ProgramsDir","path":"C:\\Example\\.."}]"""); break;
            case "rootType": doc["legacyScanRoots"] = JsonNode.Parse("""[{"type":"AppData","path":"C:\\Example"}]"""); break;
        }
        Assert.Throws<InvalidDataException>(() => Parse(doc));
    }

    [Fact]
    public void ReadsOptionalLegacyRoots()
    {
        var doc = Document();
        Assert.Empty(Parse(doc).LegacyScanRoots);
        doc["legacyScanRoots"] = JsonNode.Parse("""[{"type":"ProgramsDir","path":"C:\\Example"}]""");
        var root = Assert.Single(Parse(doc).LegacyScanRoots);
        Assert.Equal(CORE.SystemWatcher.ESourceType.ProgramsDir, root.Type);
        Assert.Equal(@"C:\Example", root.Path);
    }

    [Fact]
    public void ReadsOptionalPriorityFolders()
    {
        var doc = Document();
        Assert.Empty(Parse(doc).Scan.PriorityFolders);
        doc["scan"]!["priorityFolders"] = JsonNode.Parse("""["Example", "Example (x86)"]""");
        var folders = Parse(doc).Scan.PriorityFolders;
        Assert.Contains("example", (IReadOnlySet<string>)folders);
        Assert.Equal(2, folders.Count);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../Example")]
    [InlineData(@"Example\Child")]
    [InlineData(@"C:\Example")]
    public void RejectsPriorityFolderPaths(string name)
    {
        var doc = Document();
        doc["scan"]!["priorityFolders"] = new JsonArray(JsonValue.Create(name));
        Assert.Throws<InvalidDataException>(() => Parse(doc));
    }
}
