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
                "interfaceSuffixes": ["UI"], "shellSuffixes": ["CMD"], "launcherSuffixes": ["Start-Hub"] },
              "maintenancePairs": [{ "uninstall": "uninstall", "setup": "setup" }],
              "executablePatterns": { "utility": "^utility$", "uninstaller": "^uninstaller[.]exe$",
                "uninstallerPrefix": "^uninst", "embeddedUninstall": "uninstall",
                "separatedUninstall": "[._ -]uninstall(?:[._ -]|$)",
                "bareUninstall": "^bare$", "version": "^version$", "shipping": "^shipping$",
                "productVersionSuffix": "-build[0-9]+$",
                "updater": "^updater$", "auxiliary": "^auxiliary$", "sourceMaintenance": "^maintenance$" },
              "recognition": { "gameMarkers": ["Game.dll"], "platformApis": ["Platform.dll"],
                "technicalDirectories": ["Technical"], "architectures": ["arch64"],
                "productFolderSuffixes": ["portable"],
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
        doc["storageRoles"] = JsonNode.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "Plugins", "Configuration", "defaults.json")))!["storageRoles"]!.DeepClone();
        return PluginSettings.Parse(Encoding.UTF8.GetBytes(doc.ToJsonString()));
    }

    [Fact]
    public void ConfiguredLauncherBesideMainDoesNotCompeteForTheCard()
    {
        const string root = @"Q:\Fiction";
        const string app = root + @"\Orbit";
        const string main = app + @"\Orbit.exe";
        const string launcher = app + @"\OrbitStartHub.exe";
        var epoch = DateTimeOffset.UnixEpoch;
        var index = new PathIndexDocument(1, [root], [
            new(root, true, null, epoch, false), new(app, true, null, epoch, false),
            new(main, false, epoch, epoch, false), new(launcher, false, epoch, epoch, false),
            new(app + @"\Game.dll", false, epoch, epoch, false)
        ], [], epoch);
        var custom = Assert.Single(IndexedCards.Build(index, settings: Settings()).Cards.SelectMany(c => c.Instances));
        Assert.Equal(main, custom.MainExecutable);
        Assert.Equal(ExecutableRole.PossibleComponent, Assert.Single(custom.Executables, e => e.Path == launcher).Role);
        Assert.DoesNotContain(IndexedCards.Build(index).Cards.SelectMany(c => c.Instances),
            i => i.MainExecutable == main);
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CopiesInSharedBinKeepOnlyTheirOwnExecutableEvidence(bool verifySecond)
    {
        var epoch = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        const string parent = root + @"\Suite";
        const string bin = parent + @"\bin";
        const string orbit = bin + @"\Orbit.exe";
        const string comet = bin + @"\Comet.exe";
        const string orbitLink = root + @"\Orbit.lnk";
        const string cometLink = root + @"\Comet.lnk";
        var index = new PathIndexDocument(1, [root],
        [
            new(root, true, epoch, epoch, false), new(parent, true, epoch, epoch, false),
            new(bin, true, epoch, epoch, false),
            new(orbit, false, epoch, epoch, false)
                { Metadata = new(new ExecutableMetadata("Orbit", "Orbit Co", "Orbit.exe", "1.0", null), null, null) },
            new(comet, false, epoch, epoch, false)
                { Metadata = new(new ExecutableMetadata("Comet", "Comet Co", "Comet.exe", "2.0", null), null, null) },
            new(orbitLink, false, epoch, epoch, false) { Metadata = new(null, orbit, null) },
            new(cometLink, false, epoch, epoch, false) { Metadata = new(null, comet, null) }
        ], [], epoch);
        var orbitHash = new string('A', 64);
        var cometHash = new string('B', 64);
        var first = new CatalogEntry(Guid.NewGuid(), bin, "Orbit.exe", orbitHash, "Orbit", null, null, [], true, false);
        var second = new CatalogEntry(Guid.NewGuid(), bin, "Comet.exe", cometHash, "Comet", null, null, [], true, false);
        var report = IndexedCards.Build(index, catalog: new ProductCatalog([], [first, second]),
            identityProofs: [new(orbit, orbitHash, epoch), new(comet, verifySecond ? cometHash : orbitHash, epoch)],
            settings: Settings());
        var copies = report.Cards.Where(c => c.Kind == "CatalogCopy").SelectMany(c => c.Instances).ToArray();
        var orbitCopy = Assert.Single(copies, c => c.CatalogId == first.Id);
        var cometCopy = Assert.Single(copies, c => c.CatalogId == second.Id);
        Assert.Equal("Verified", orbitCopy.State);
        Assert.Equal(orbit, orbitCopy.MainExecutable);
        Assert.Equal(orbit, Assert.Single(orbitCopy.Executables).Path);
        Assert.Contains(orbitCopy.Evidence, e => e.Source == "PE: " + orbit);
        Assert.Contains(orbitCopy.Evidence, e => e.Source == "Shortcut: " + orbitLink);
        Assert.DoesNotContain(orbitCopy.Evidence, e => e.Source == "PE: " + comet || e.Source == "Shortcut: " + cometLink);
        Assert.DoesNotContain(orbitCopy.Executables, e => e.Path == comet);
        var observation = Assert.Single(report.Cards.Where(c => c.Kind != "CatalogCopy").SelectMany(c => c.Instances),
            i => i.Path == bin);
        Assert.Null(observation.MainExecutable);
        Assert.Contains(observation.Executables, e => e.Path == orbit);
        Assert.Contains(observation.Executables, e => e.Path == comet);
        if (verifySecond)
        {
            Assert.Equal("Verified", cometCopy.State);
            Assert.Equal(comet, cometCopy.MainExecutable);
            Assert.Equal(comet, Assert.Single(cometCopy.Executables).Path);
            Assert.Contains(cometCopy.Evidence, e => e.Source == "PE: " + comet);
            Assert.Contains(cometCopy.Evidence, e => e.Source == "Shortcut: " + cometLink);
            Assert.DoesNotContain(cometCopy.Evidence, e => e.Source == "PE: " + orbit || e.Source == "Shortcut: " + orbitLink);
        }
        else
        {
            Assert.Equal("IdentityNotReverified", cometCopy.State);
            Assert.Null(cometCopy.MainExecutable);
            Assert.Empty(cometCopy.Executables);
            Assert.DoesNotContain(cometCopy.Evidence, e => e.Source.StartsWith("PE: ") || e.Source.StartsWith("Shortcut: "));
            Assert.Contains(report.Cards.Where(c => c.Kind != "CatalogCopy").SelectMany(c => c.Instances),
                i => i.Executables.Any(e => e.Path == comet));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SimpleCopyConsumesObservationOnlyWhenHashMatches(bool matches)
    {
        var epoch = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        const string folder = root + @"\Orbit";
        const string executable = folder + @"\Orbit.exe";
        var index = new PathIndexDocument(1, [root],
        [
            new(root, true, epoch, epoch, false), new(folder, true, epoch, epoch, false),
            new(executable, false, epoch, epoch, false)
        ], [], epoch);
        var hash = new string('A', 64);
        var copy = new CatalogEntry(Guid.NewGuid(), folder, "Orbit.exe", hash, "Orbit", null, null, [], true, false);
        var observations = IndexedCards.Build(index, settings: Settings()).Cards;
        Assert.Null(Assert.Single(observations, c => c.Instances.Any(i => i.Path == folder)).Instances[0].MainExecutable);
        var report = IndexedCards.Build(index, catalog: new ProductCatalog([], [copy]),
            identityProofs: [new(executable, matches ? hash : new string('B', 64), epoch)], settings: Settings());
        Assert.Single(report.Cards, c => c.Kind == "CatalogCopy");
        Assert.Equal(!matches, report.Cards.Where(c => c.Kind != "CatalogCopy")
            .SelectMany(c => c.Instances).Any(i => i.Path == folder));
    }

    [Theory]
    [InlineData(@"bin\Orbit.exe", "simple", true)]
    [InlineData(@"bin\arch64\Orbit.exe", "simple", true)]
    [InlineData(@"other\Orbit.exe", "simple", false)]
    [InlineData(@"bin\Orbit.exe", "separateRoot", false)]
    [InlineData(@"bin\Orbit.exe", "incomplete", false)]
    [InlineData(@"bin\arch64\Orbit.exe", "missingDirectory", false)]
    [InlineData(@"bin\Orbit.exe", "maintenance", false)]
    public void NestedCopyConsumesOnlyUnambiguousLocalObservation(string relative, string context, bool consumes)
    {
        var epoch = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        const string folder = root + @"\Orbit";
        var executable = Path.Combine(folder, relative);
        var binary = Path.GetDirectoryName(executable)!;
        var entries = new List<IndexEntry>
        {
            new(root, true, epoch, epoch, false), new(folder, true, epoch, epoch, false)
        };
        var directories = new Stack<string>();
        for (var p = binary; p != folder; p = Path.GetDirectoryName(p)!)
            directories.Push(p);
        foreach (var directory in directories)
            if (context != "missingDirectory" || directory != folder + @"\bin")
                entries.Add(new(directory, true, epoch, epoch, false));
        entries.Add(new(executable, false, epoch, epoch, false));
        if (context == "maintenance")
        {
            entries.Add(new(Path.Combine(binary, "uninstaller.exe"), false, epoch, epoch, false));
            entries.Add(new(Path.Combine(binary, "Game.dll"), false, epoch, epoch, false));
        }
        var index = new PathIndexDocument(1, context == "separateRoot" ? [root, binary] : [root],
            entries.ToArray(), context == "incomplete" ? [new(binary, "Incomplete")] : [], epoch);
        var hash = new string('A', 64);
        var copy = new CatalogEntry(Guid.NewGuid(), folder, relative, hash, "Orbit", null, null, [], true, false);
        var report = IndexedCards.Build(index, catalog: new ProductCatalog([], [copy]),
            identityProofs: [new(executable, hash, epoch)], settings: Settings());
        Assert.Equal(context == "incomplete" ? "IdentityNotReverified" : "Verified",
            Assert.Single(report.Cards, c => c.Kind == "CatalogCopy").Instances[0].State);
        Assert.Equal(!consumes, report.Cards.Where(c => c.Kind != "CatalogCopy")
            .SelectMany(c => c.Instances).Any(i => i.Path == binary));
        if (context == "maintenance")
        {
            var observation = Assert.Single(report.Cards.Where(c => c.Kind != "CatalogCopy").SelectMany(c => c.Instances),
                i => i.Path == binary);
            Assert.Contains(observation.Executables, e => e.Path == Path.Combine(binary, "uninstaller.exe")
                && e.Role == ExecutableRole.Maintenance);
        }
    }
}
