using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Library;
using CORE.History;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CORE.Plugins.Configuration;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexedCardTests
{
    private static PluginSettings Settings()
    {
        var definitions = new JsonObject();
        foreach (var key in LegacyRuleCompiler.Required)
            definitions[key] = key.StartsWith("Has", StringComparison.Ordinal)
                ? JsonSerializer.SerializeToNode(new { kind = "RequireAnyRegex", args = new[] { "example" } })
                : JsonSerializer.SerializeToNode(new { kind = "EntityRules", args = new object[]
                    { key, new { @ref = "TypeDetection.Application" }, 1, new { @ref = "HasBin" } } });
        var doc = JsonNode.Parse("""
            {
              "version": 1,
              "launchRanking": { "architectureSuffixes": ["X64"], "supportSuffixes": ["HELPER"],
                "technicalNames": ["SERVICE"], "utilitySuffixes": ["CLI"],
                "interfaceSuffixes": ["UI"], "shellSuffixes": ["CMD"] },
              "executablePatterns": { "utility": "^utility$", "uninstaller": "^uninstaller$",
                "bareUninstall": "^bare$", "version": "^version$", "shipping": "^shipping$",
                "updater": "^updater$", "auxiliary": "^auxiliary$", "sourceMaintenance": "^maintenance$" },
              "recognition": { "gameMarkers": ["Game.dll"], "platformApis": ["Platform.dll"],
                "technicalDirectories": ["Technical"], "architectures": ["arch64"],
                "binaryDirectories": ["bin"], "interfaceDirectories": ["ui"],
                "supportDirectories": ["PocketSupport"] },
              "scan": { "maxScanDepth": 2, "maxDataScanDepth": 1, "maxAppIndexerDepth": 4,
                "appLazyIndexerDepth": 3, "indexerBlacklist": ["cache"] },
              "environment": {
                "systemDrive": ["Drive"], "systemRoot": ["Root"], "appData": ["Data"],
                "user": ["User"], "home": ["Home"], "programData": ["Shared"],
                "programFiles": ["Programs", "Programs32"], "commonFiles": ["Common", "Common32"],
                "temp": ["Temp"] },
              "folders": { "containers": ["Apps"], "excluded": ["Private"], "support": ["Support"],
                "cache": ["Cache"], "plugin": ["Plugins"], "artifact": ["Extensions"] },
              "artifacts": { "packageExtensions": [".pkg"], "nugetExtensions": [".nuget"],
                "pluginExtensions": [".plug"], "packageFiles": ["a.xml", "b.xml"],
                "extensionManifest": "manifest.xml", "extensionContentTypes": "types.xml",
                "assemblyExtension": ".dll" },
              "profiles": [{ "id": "Cache", "type": "Cache", "role": "Cache",
                "folderPattern": "^cache$", "filePattern": "cache$" }],
              "applicationRules": [{ "id": "app", "folder": "Example", "file": "*.exe",
                "role": "Application", "owner": "Example" }],
              "artifactRules": [{ "id": "custom", "folder": "Example", "file": "*.custom", "kind": "Plugin" }]
            }
            """)!.AsObject();
        doc["legacyDetectors"] = definitions;
        return PluginSettings.Parse(Encoding.UTF8.GetBytes(doc.ToJsonString()));
    }

    [Fact]
    public void RecognitionUsesSuppliedSettingsWithoutChangingGlobalDefaults()
    {
        const string root = @"Q:\Fiction";
        const string game = root + @"\Orbit";
        const string platform = root + @"\PlatformOnly";
        const string package = root + @"\PackageOnly";
        const string technical = root + @"\Technical\Editor";
        const string support = root + @"\PocketSupport\Editor";
        const string parent = root + @"\Viewer";
        const string architecture = parent + @"\arch64";
        var epoch = DateTimeOffset.UnixEpoch;
        IndexEntry Dir(string path) => new(path, true, null, epoch, false);
        IndexEntry File(string path) => new(path, false, epoch, epoch, false);
        var index = new PathIndexDocument(1, [root],
        [
            Dir(root), Dir(game), File(game + @"\Orbit.exe"), File(game + @"\Game.dll"),
            Dir(platform), File(platform + @"\Platform.dll"),
            Dir(package), File(package + @"\a.xml"), File(package + @"\b.xml"),
            Dir(root + @"\Technical"), Dir(technical), File(technical + @"\Editor.exe"),
            File(technical + @"\Editor.dll"), File(technical + @"\Editor.runtimeconfig.json"),
            Dir(root + @"\PocketSupport"), Dir(support), File(support + @"\Editor.exe"),
            Dir(parent), File(parent + @"\Viewer.exe"), Dir(architecture), File(architecture + @"\Viewer.exe")
        ], [], epoch);
        IndexedCardInstance[] Instances(PluginSettings? settings = null) =>
            IndexedCards.Build(index, settings: settings).Cards.SelectMany(c => c.Instances).ToArray();
        var custom = Instances(Settings());
        var defaults = Instances();
        Assert.Contains(custom.Single(i => i.Path == game).Evidence,
            e => e.Detail == "IndependentProductMarker");
        Assert.Contains(custom.Single(i => i.Path == platform).Evidence,
            e => e.Detail == "PlatformApiOnlyHint");
        Assert.Contains(custom, i => i.Path == package);
        Assert.Contains(custom.Single(i => i.Path == package).Evidence, e => e.Detail == "PackageManifestSet");
        Assert.DoesNotContain(defaults, i => i.Path == package || i.Path == platform);
        Assert.Contains(custom.Single(i => i.Path == technical).Evidence, e => e.Detail == "TechnicalContext");
        Assert.Contains(custom.Single(i => i.Path == support).Evidence, e => e.Detail == "SupportLocation");
        Assert.DoesNotContain(defaults.Single(i => i.Path == technical).Evidence, e => e.Detail == "TechnicalContext");
        Assert.DoesNotContain(defaults.Single(i => i.Path == support).Evidence, e => e.Detail == "SupportLocation");
        Assert.DoesNotContain(defaults.Single(i => i.Path == game).Evidence, e => e.Detail == "IndependentProductMarker");
        Assert.Equal(ExecutableRole.PossibleComponent, Assert.Single(custom.Single(i => i.Path == architecture).Executables).Role);
        Assert.Equal(ExecutableRole.PossibleProduct, Assert.Single(defaults.Single(i => i.Path == architecture).Executables).Role);
        var stale = index with { Entries = index.Entries.Select(e =>
            e.Path == package + @"\b.xml" ? e with { Stale = true } : e).ToArray() };
        var stalePackage = IndexedCards.Build(stale, settings: Settings()).Cards.SelectMany(c => c.Instances)
            .Single(i => i.Path == package);
        Assert.DoesNotContain(stalePackage.Evidence, e => e.Detail == "PackageManifestSet");
        Assert.Null(stalePackage.MainExecutable);
    }

    [Fact]
    public void DirectoryClaimsAndConfiguredRulesRemainHints()
    {
        var epoch = DateTimeOffset.UtcNow;
        const string folder = @"Q:\Fiction\Example";
        const string key = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Fiction";
        var index = new PathIndexDocument(1, [@"Q:\Fiction"],
            [new(folder, true, epoch, epoch, false), new(folder + @"\Example.exe", false, epoch, epoch, false),
             new(folder + @"\thing.custom", false, epoch, epoch, false)], [], epoch);
        var report = IndexedCards.Build(index, settings: Settings());
        var candidate = Assert.Single(report.Cards, c => c.Instances.Any(i => i.Path == folder));
        Assert.Contains(candidate.Instances[0].Evidence, e => e.Source == "Configured application rule: app" && !e.Confirmed);
        Assert.Contains(Assert.Single(report.Cards, c => c.Kind == "Artifact").Instances[0].Evidence,
            e => e.Source == "Configured artifact rule: custom");
        var empty = index with { Entries = [new(folder, true, epoch, epoch, false)] };
        var claim = IndexedCards.Build(empty, settings: Settings(), includeRegistry: true,
            sources: [new(UnconventionalSourceKind.Registry, key,
                """{"DisplayName":"Example","InstallLocation":"Q:\\Fiction\\Example","DisplayVersion":null}""",
                epoch, null)]);
        var instance = Assert.Single(claim.Cards).Instances[0];
        Assert.Equal("DirectoryClaim", instance.State);
        Assert.Null(instance.MainExecutable);
    }

    [Fact]
    public void VerifiedCopyRetainsIndexedEvidenceAndRejectsConflictingPassportIdentity()
    {
        var epoch = DateTimeOffset.UtcNow;
        const string folder = @"Q:\Fiction\Orbit";
        const string executable = @"Q:\Fiction\Orbit\Orbit.exe";
        var hash = new string('A', 64);
        var index = new PathIndexDocument(1, [@"Q:\Fiction"],
            [new(folder, true, epoch, epoch, false), new(executable, false, epoch, epoch, false),
             new(folder + @"\UnityPlayer.dll", false, epoch, epoch, false)], [], epoch);
        var copy = new CatalogEntry(Guid.NewGuid(), folder, "Orbit.exe", hash, "Orbit", null, null, [], true, false);
        var wrong = new InstallationPassport(Guid.NewGuid(), "observation", copy.Id.ToString("N"), "Orbit",
            epoch, true, [new(epoch, folder, null, [], [])], []);
        var report = IndexedCards.Build(index, catalog: new ProductCatalog([], [copy]), passports: [wrong],
            identityProofs: [new(executable, hash, epoch)], settings: Settings());
        var catalog = Assert.Single(report.Cards, c => c.Kind == "CatalogCopy").Instances[0];
        Assert.Null(catalog.PassportId);
        Assert.Contains(catalog.Evidence, e => e.Source == "IndexedRecognition");
        Assert.Contains(catalog.Executables, e => e.Path == executable);
        Assert.Contains(report.Cards, c => c.Kind == "Passport");
        Assert.Equal(report.Cards.Length, report.Statistics.Cards);
        Assert.Equal(report.Cards.Sum(c => c.Instances.Length), report.Statistics.Instances);
    }

    [Fact]
    public void CatalogChoicesRequireMatchingCurrentProof()
    {
        var epoch = DateTimeOffset.UtcNow;
        const string folder = @"Q:\Fiction\Editor";
        const string executable = @"Q:\Fiction\Editor\Editor.exe";
        var hash = new string('A', 64);
        var index = new PathIndexDocument(1, [@"Q:\Fiction"],
            [new(folder, true, epoch, epoch, false), new(executable, false, epoch, epoch, false)], [], epoch);
        var copy = new CatalogEntry(Guid.NewGuid(), folder, "Editor.exe", hash, "Editor", null, null, [], true, false);
        var catalog = new ProductCatalog([], [copy]);
        var mismatch = IndexedCards.Build(index, catalog: catalog,
            identityProofs: [new(executable, new string('B', 64), epoch)]);
        Assert.Equal("IdentityNotReverified", Assert.Single(mismatch.Cards, c => c.Kind == "CatalogCopy").Instances[0].State);
        var matched = IndexedCards.Build(index, catalog: catalog, identityProofs: [new(executable, hash, epoch)]);
        Assert.Equal("Verified", Assert.Single(matched.Cards, c => c.Kind == "CatalogCopy").Instances[0].State);
        var conflicting = IndexedCards.Build(index, catalog: catalog,
            identityProofs: [new(executable, hash, epoch), new(executable, new string('B', 64), epoch)]);
        Assert.Equal("IdentityNotReverified", Assert.Single(conflicting.Cards, c => c.Kind == "CatalogCopy").Instances[0].State);
    }

    [Fact]
    public void StaleProofCannotVerifyAReplacement()
    {
        var epoch = DateTimeOffset.UtcNow;
        const string folder = @"Q:\Fiction\Editor";
        const string executable = @"Q:\Fiction\Editor\Editor.exe";
        var hash = new string('A', 64);
        var index = new PathIndexDocument(1, [@"Q:\Fiction"],
            [new(folder, true, epoch, epoch, false), new(executable, false, epoch, epoch, true)], [], epoch);
        var copy = new CatalogEntry(Guid.NewGuid(), folder, "Editor.exe", hash, "Editor", null, null, [], true, false);
        var report = IndexedCards.Build(index, catalog: new ProductCatalog([], [copy]),
            identityProofs: [new(executable, hash, epoch)]);
        Assert.Null(Assert.Single(report.Cards, c => c.Kind == "CatalogCopy").Instances[0].MainExecutable);
    }
}
