using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CORE.Indexing;
using CORE.Plugins.Configuration;
using Xunit;

namespace Strata.Core.Tests;

public sealed class UnconventionalEvidenceTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(10);
    private const string RegistryKey = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";

    // All paths are fictional strings. No filesystem or registry adapter is used.
    private static PathIndexDocument Snapshot(params (string Path, bool Directory, bool Stale)[] rows) =>
        new(1, [@"Q:\Fiction", @"R:\Fiction"], rows.Select(r =>
            new IndexEntry(r.Path, r.Directory, Time, Time, r.Stale)).ToArray(), [], Time);

    private static UnconventionalSource Registry(string key, string dir, DateTimeOffset? observed = null) =>
        new(UnconventionalSourceKind.Registry, RegistryKey + key,
            JsonSerializer.Serialize(new { DisplayName = key, InstallLocation = dir }),
            observed ?? Time, null);

    private static UnconventionalSource Steam(string path, string id, string name, string folder) =>
        new(UnconventionalSourceKind.SteamManifest, path,
            $$""" "AppState" { "appid" "{{id}}" "name" "{{name}}" "installdir" "{{folder}}" } """,
            Time, Time);

    private static PluginSettings MaintenanceSettings()
    {
        var defaults = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json"));
        var additions = Encoding.UTF8.GetBytes("""{"version":1,"maintenancePairs":[{"uninstall":"Remove","setup":"Deploy"}]}""");
        return PluginSettings.ParseWithAdditions(defaults, additions);
    }

    [Fact]
    public void RegistryKeepsMaintenanceObservationsOutsideProductExecutables()
    {
        const string folder = @"Q:\Fiction\Editor";
        string[] files = ["Editor.exe", "Remove Editor.exe", "EditorRemove.exe", "EditorDeploy.exe"];
        var index = Snapshot([(folder, true, false), .. files.Select(file => (folder + @"\" + file, false, false))]);
        var report = UnconventionalEvidence.Evaluate(index, [Registry("Editor", folder)], true,
            null, true, MaintenanceSettings());
        var candidate = Assert.Single(report.Candidates);
        Assert.Equal(UnconventionalState.Observed, candidate.State);
        Assert.Equal(folder + @"\Editor.exe", Assert.Single(candidate.Executables));
        Assert.Equal(files.Select(file => folder + @"\" + file).Order(StringComparer.OrdinalIgnoreCase),
            report.Executables.Select(e => e.Path));
        Assert.All(report.Executables, e => Assert.Equal(UnconventionalState.Observed, e.State));
    }

    [Fact]
    public void RegistryWithOnlyPairedToolsKeepsIncompleteDirectoryClaim()
    {
        const string folder = @"Q:\Fiction\Editor";
        var index = Snapshot((folder, true, false), (folder + @"\EditorRemove.exe", false, false),
            (folder + @"\EditorDeploy.exe", false, false));
        var report = UnconventionalEvidence.Evaluate(index, [Registry("Editor", folder)], true,
            null, true, MaintenanceSettings());
        var candidate = Assert.Single(report.Candidates);
        Assert.Equal(folder, candidate.Directory);
        Assert.True(candidate.CurrentSourceAndDirectory);
        Assert.Equal(UnconventionalState.Incomplete, candidate.State);
        Assert.Empty(candidate.Executables);
        Assert.Equal(2, report.Executables.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RegistryDoesNotPairStaleOrDifferentDirectoryTools(bool differentDirectory)
    {
        const string folder = @"Q:\Fiction\Editor";
        var partner = folder + (differentDirectory ? @"\bin\EditorDeploy.exe" : @"\EditorDeploy.exe");
        var index = Snapshot((folder, true, false), (folder + @"\Editor.exe", false, false),
            (folder + @"\EditorRemove.exe", false, false), (partner, false, !differentDirectory));
        var report = UnconventionalEvidence.Evaluate(index, [Registry("Editor", folder)], true,
            null, true, MaintenanceSettings());
        var candidate = Assert.Single(report.Candidates);
        Assert.Contains(folder + @"\EditorRemove.exe", candidate.Executables);
        Assert.Contains(report.Executables, e => e.Path == partner &&
            e.State == (differentDirectory ? UnconventionalState.Observed : UnconventionalState.Stale));
    }

    [Fact]
    public void ManifestAndRegistryKeepOnlyTheProductWhenOneToolAlsoMatchesTheSourceFilter()
    {
        const string folder = @"Q:\Fiction\steamapps\common\Editor";
        const string manifest = @"Q:\Fiction\steamapps\appmanifest_42.acf";
        var index = Snapshot((manifest, false, false), (folder, true, false),
            (folder + @"\Editor.exe", false, false), (folder + @"\EditorRemove.exe", false, false),
            (folder + @"\EditorDeploy.exe", false, false));
        var doc = JsonNode.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "Plugins", "Configuration", "defaults.json")))!;
        doc["executablePatterns"]!["sourceMaintenance"] = "^EditorDeploy$";
        var settings = PluginSettings.ParseWithAdditions(Encoding.UTF8.GetBytes(doc.ToJsonString()),
            Encoding.UTF8.GetBytes("""{"version":1,"maintenancePairs":[{"uninstall":"Remove","setup":"Deploy"}]}"""));
        var report = UnconventionalEvidence.Evaluate(index,
            [Steam(manifest, "42", "Editor", "Editor"), Registry("Editor", folder)], true, null, false, settings);
        Assert.Equal(2, report.Candidates.Length);
        Assert.All(report.Candidates, c => Assert.Equal(folder + @"\Editor.exe", Assert.Single(c.Executables)));
    }

    [Fact]
    public void AnOlderPeerCannotCompleteAPairThroughANewerAlias()
    {
        const string root = @"Q:\Fiction";
        const string alias = @"R:\Fiction";
        const string folder = root + @"\Editor";
        var index = new PathIndexDocument(1, [root],
        [
            new(folder, true, Time, Time, false),
            new(folder + @"\EditorRemove.exe", false, Time, Time, false),
            new(folder + @"\EditorDeploy.exe", false, Time, Time.AddMinutes(-1), false)
        ], [], Time)
        {
            AllVolumes = true,
            Topology = new(Time, [new("fiction", [root, alias], root, true, Time, null)], [])
        };
        var report = UnconventionalEvidence.Evaluate(index,
            [Registry("Direct", folder), Registry("Alias", alias + @"\Editor")], true, null, false, MaintenanceSettings());
        Assert.Empty(report.Candidates.Single(c => c.Name == "Direct").Executables);
        Assert.Equal(folder + @"\EditorRemove.exe", Assert.Single(report.Candidates.Single(c => c.Name == "Alias").Executables));
    }

    [Fact]
    public void RegistryExecutablesUseOnlyConfiguredBinaryDirectories()
    {
        const string folder = @"Q:\Fiction\Portable\Ink";
        var index = Snapshot((folder, true, false), (folder + @"\Ink.exe", false, false),
            (folder + @"\bin\Old.exe", false, false),
            (folder + @"\Payload Files\Ink64.exe", false, false),
            (folder + @"\Frontend\InkUI.exe", false, false));
        var path = Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json");
        var doc = JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
        doc["recognition"]!["binaryDirectories"] = new JsonArray("Payload Files");
        doc["recognition"]!["interfaceDirectories"] = new JsonArray("Frontend");
        var settings = PluginSettings.Parse(Encoding.UTF8.GetBytes(doc.ToJsonString()));
        var source = Registry("Ink", folder);
        var candidate = Assert.Single(UnconventionalEvidence.Evaluate(index, [source], true,
            null, false, settings).Candidates);
        Assert.Equal(UnconventionalState.Observed, candidate.State);
        Assert.Equal(new[] { folder + @"\Ink.exe", folder + @"\Payload Files\Ink64.exe" }, candidate.Executables);
        var defaults = Assert.Single(UnconventionalEvidence.Evaluate(index, [source], true).Candidates);
        Assert.Contains(folder + @"\bin\Old.exe", defaults.Executables);
        Assert.DoesNotContain(folder + @"\Payload Files\Ink64.exe", defaults.Executables);
        Assert.DoesNotContain(folder + @"\Frontend\InkUI.exe", defaults.Executables);
    }

    [Fact]
    public void ManifestCopiesDoNotConflictAcrossLibrariesOrPublishers()
    {
        const string first = @"Q:\Fiction\Apps\Sketch";
        const string second = @"R:\Fiction\Apps\Sketch";
        const string third = @"R:\Fiction\Apps\OtherSketch";
        const string game1 = @"Q:\Fiction\steamapps\common\Star";
        const string game2 = @"R:\Fiction\steamapps\common\Star";
        const string steam1 = @"Q:\Fiction\steamapps\appmanifest_42.acf";
        const string steam2 = @"R:\Fiction\steamapps\appmanifest_42.acf";
        var index = Snapshot((first, true, false), (first + @"\Sketch.exe", false, false),
            (second, true, false), (second + @"\Sketch.exe", false, false),
            (third, true, false), (third + @"\Sketch.exe", false, false),
            (game1, true, false), (game1 + @"\Star.exe", false, false),
            (game2, true, false), (game2 + @"\Star.exe", false, false),
            (steam1, false, false), (steam2, false, false),
            (first + @"\AppxManifest.xml", false, false),
            (second + @"\AppxManifest.xml", false, false),
            (third + @"\AppxManifest.xml", false, false));
        UnconventionalSource Appx(string dir, string publisher) =>
            new(UnconventionalSourceKind.ApplicationManifest, dir + @"\AppxManifest.xml",
                $"<Package><Identity Name='Sketch' Publisher='{publisher}'/></Package>", Time, Time);
        var candidates = UnconventionalEvidence.Evaluate(index, [
            Appx(first, "Publisher A"), Appx(second, "Publisher A"), Appx(third, "Publisher B"),
            Steam(steam1, "42", "Star", "Star"), Steam(steam2, "42", "Star", "Star")
        ]).Candidates;
        Assert.Equal(5, candidates.Length);
        Assert.All(candidates, c =>
        {
            Assert.Equal(UnconventionalState.Observed, c.State);
            Assert.Empty(c.Conflicts);
        });
        Assert.Equal(candidates.Single(c => c.Directory == first).ProductId,
            candidates.Single(c => c.Directory == second).ProductId);
        Assert.NotEqual(candidates.Single(c => c.Directory == first).ProductId,
            candidates.Single(c => c.Directory == third).ProductId);
    }

    [Fact]
    public void SameSteamManifestWithContradictoryTargetsConflicts()
    {
        const string manifest = @"Q:\Fiction\steamapps\appmanifest_42.acf";
        const string first = @"Q:\Fiction\steamapps\common\Star";
        const string second = @"Q:\Fiction\steamapps\common\Other";
        var index = Snapshot((manifest, false, false), (first, true, false),
            (first + @"\Star.exe", false, false), (second, true, false),
            (second + @"\Other.exe", false, false));
        var candidates = UnconventionalEvidence.Evaluate(index, [
            Steam(manifest, "42", "Star", "Star"), Steam(manifest, "42", "Star", "Other")
        ]).Candidates;
        Assert.Equal(2, candidates.Length);
        Assert.All(candidates, c =>
        {
            Assert.Equal(UnconventionalState.Observed, c.State);
            Assert.Single(c.Conflicts);
        });
    }

    [Fact]
    public void MultiVolumeLabelsMeasurePrecisionAmbiguityAndMisses()
    {
        const string editor = @"Q:\Fiction\Portable\Ink";
        const string game = @"R:\Fiction\steamapps\common\Star";
        const string app = @"Q:\Fiction\Loose\Sketch";
        const string shared = @"R:\Fiction\Tools\Shared";
        const string missed = @"R:\Fiction\Portable\Unlisted";
        const string steam = @"R:\Fiction\steamapps\appmanifest_42.acf";
        const string manifest = app + @"\AppxManifest.xml";
        var index = Snapshot((editor, true, false), (editor + @"\Ink.exe", false, false),
            (game, true, false), (game + @"\Star.exe", false, false), (steam, false, false),
            (app, true, false), (app + @"\Sketch.exe", false, false), (manifest, false, false),
            (shared, true, false), (shared + @"\Helper.exe", false, false),
            (missed, true, false), (missed + @"\Unlisted.exe", false, false),
            (@"Q:\Fiction\Portable\InkArchive", true, false),
            (@"Q:\Fiction\Portable\InkArchive\Ink.exe", false, false));
        UnconventionalSource[] sources = [
            Registry("Ink", editor), Steam(steam, "42", "Star", "Star"),
            new(UnconventionalSourceKind.ApplicationManifest, manifest,
                "<Package><Identity Name='Sketch'/></Package>", Time, Time),
            Registry("ToolA", shared), Registry("ToolB", shared),
            Registry("OldInk", @"Q:\Fiction\Portable\InkArchive", Time.AddDays(-1))
        ];
        var disabled = UnconventionalEvidence.Evaluate(index, sources);
        Assert.DoesNotContain(disabled.Candidates, c => c.Kind == UnconventionalSourceKind.Registry);
        var report = UnconventionalEvidence.Evaluate(index, sources, true);
        var accepted = report.Candidates.Where(c => c.State == UnconventionalState.Observed &&
            c.Conflicts.Length == 0).ToArray();
        // Ground truth includes an unlisted portable copy which no supplied source identifies.
        var truth = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { editor, game, app, missed };
        var truePositives = accepted.Count(c => truth.Contains(c.Directory));
        var falsePositives = accepted.Length - truePositives;
        var misses = truth.Count(path => !accepted.Any(c => StringComparer.OrdinalIgnoreCase.Equals(c.Directory, path)));
        Assert.Equal(3, truePositives);
        Assert.Equal(0, falsePositives);
        Assert.Equal(1, misses);
        Assert.Equal(2, report.Candidates.Count(c => c.Conflicts.Length > 0));
        Assert.Contains(report.Candidates, c => c.Name == "OldInk" && c.State == UnconventionalState.Invalidated);
        Assert.Contains(report.Executables, e => e.Path == missed + @"\Unlisted.exe");
        Assert.DoesNotContain(report.Candidates, c => c.Directory == missed);
    }

    [Fact]
    public void ChangedMissingAndBlockedSourcesCannotBindCopies()
    {
        const string folder = @"R:\Fiction\steamapps\common\Star";
        const string manifest = @"R:\Fiction\steamapps\appmanifest_42.acf";
        var index = Snapshot((folder, true, false), (folder + @"\Star.exe", false, false),
            (manifest, false, false));
        var source = Steam(manifest, "42", "Star", "Star");
        var changed = index with { Entries = index.Entries.Select(e =>
            e.Path == manifest ? e with { LastWriteUtc = Time.AddMinutes(1) } : e).ToArray() };
        Assert.Equal(UnconventionalState.Invalidated,
            UnconventionalEvidence.Evaluate(changed, [source]).Candidates.Single().State);
        var denied = index with { Issues = [new(folder, "AccessDenied")] };
        Assert.Equal(UnconventionalState.Incomplete,
            UnconventionalEvidence.Evaluate(denied, [source]).Candidates.Single().State);
        var missing = index with { Entries = index.Entries.Where(e => e.Path != folder).ToArray() };
        Assert.Equal(UnconventionalState.Missing,
            UnconventionalEvidence.Evaluate(missing, [source]).Candidates.Single().State);
        var next = index with { RefreshedUtc = Time.AddMinutes(1) };
        Assert.NotEqual(UnconventionalState.Observed,
            UnconventionalEvidence.Evaluate(next, [source]).Candidates.Single().State);
        Assert.Equal(UnconventionalState.Invalidated, UnconventionalEvidence.Evaluate(index,
            [source with { ObservedUtc = Time.AddMinutes(1) }]).Candidates.Single().State);
    }

    [Fact]
    public void IndependentCopiesAndContradictoryKeysRemainSeparate()
    {
        const string first = @"Q:\Fiction\Portable\Ink";
        const string second = @"R:\Fiction\Portable\Ink";
        const string misleading = @"R:\Fiction\Portable\InkArchive";
        const string maintenance = @"Q:\Fiction\Portable\SetupOnly";
        var index = Snapshot((first, true, false), (first + @"\Ink.exe", false, false),
            (second, true, false), (second + @"\Ink.exe", false, false),
            (misleading, true, false), (misleading + @"\Ink.exe", false, false),
            (maintenance, true, false), (maintenance + @"\uninstall.exe", false, false));
        var report = UnconventionalEvidence.Evaluate(index, [
            Registry("InkFirst", first), Registry("InkSecond", second),
            Registry("InkFirst", second), Registry("OldInk", misleading, Time.AddDays(-1)),
            Registry("SetupOnly", maintenance),
            Registry("Future", misleading, DateTimeOffset.UtcNow.AddDays(1))
        ], true);
        Assert.Equal(2, report.Candidates.Count(c => c.Name == "InkFirst" && c.Conflicts.Length > 0));
        Assert.Contains(report.Candidates, c => c.Name == "InkSecond" && c.Conflicts.Length > 0);
        Assert.All(report.Candidates.Where(c => c.Name is "OldInk" or "Future"), c =>
        {
            Assert.Equal(UnconventionalState.Invalidated, c.State);
            Assert.Empty(c.Conflicts);
        });
        Assert.Equal(UnconventionalState.Incomplete, report.Candidates.Single(c => c.Name == "SetupOnly").State);
        var independent = UnconventionalEvidence.Evaluate(index,
            [Registry("InkFirst", first), Registry("InkSecond", second),
             Registry("OldInk", first, Time.AddDays(-1))], true);
        Assert.All(independent.Candidates.Where(c => c.State == UnconventionalState.Observed),
            c => Assert.Empty(c.Conflicts));
    }

    [Fact]
    public void RejectsMalformedAndEscapingManifestsWithoutOpeningPaths()
    {
        const string manifest = @"R:\Fiction\steamapps\appmanifest_42.acf";
        var index = Snapshot();
        var report = UnconventionalEvidence.Evaluate(index, [
            Steam(manifest, "42", "Star", ".."),
            Steam(manifest, "43", "Star", "Star"),
            new(UnconventionalSourceKind.ApplicationManifest, @"Q:\Fiction\AppxManifest.xml",
                "<!DOCTYPE Package [<!ENTITY x 'bad'>]><Package><Identity Name='&x;'/></Package>", Time, Time)
        ]);
        Assert.Empty(report.Candidates);
        Assert.Equal(3, report.Rejected.Length);
    }

    [Fact]
    public void SqliteCorroborationAndCliUseConfinedFiles()
    {
        using var fixture = new ConfinedFixture();
        var folder = fixture.DirectoryAt("apps");
        var indexPath = fixture.FileAt("index.db");
        var sourcesPath = fixture.FileAt("sources.json");
        var exe = Path.Combine(folder, "Ink.exe");
        var index = new PathIndexDocument(1, [folder],
            [new(folder, true, null, Time, false), new(exe, false, Time, Time, false),
             new(Path.Combine(folder, "notes.txt"), false, Time, Time, false)], [], Time);
        PathIndex.Save(indexPath, index);
        var subset = PathIndex.LoadCorroboration(indexPath);
        Assert.Contains(subset.Entries, e => e.Path == exe);
        Assert.DoesNotContain(subset.Entries, e => e.Path.EndsWith("notes.txt"));
        File.WriteAllText(fixture.PathFor("sources.json"), JsonSerializer.Serialize(new[] { Registry("Ink", folder) }));
        using var output = new StringWriter();
        Assert.True(UnconventionalCommands.Run(["index", "corroborate", indexPath, sourcesPath, "--registry"],
            output: output));
        Assert.Contains("Observed", output.ToString());
        File.WriteAllText(fixture.PathFor("sources.json"),
            """[{"SourcePath":"key","Content":"{}","ObservedUtc":"2020-01-01T00:00:00Z"}]""");
        Assert.Throws<ArgumentException>(() => UnconventionalCommands.Run(
            ["index", "corroborate", indexPath, sourcesPath, "--registry"], output: output));
    }

    [Fact]
    public void CliUsesOnlyExplicitInputsAndRegistryOptIn()
    {
        const string folder = @"Q:\Fiction\Portable\Ink";
        var index = Snapshot((folder, true, false), (folder + @"\Ink.exe", false, false));
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[] { Registry("Ink", folder) }));
        using var output = new StringWriter();
        Assert.True(UnconventionalCommands.Run(["index", "corroborate", "index", "sources", "--registry"],
            path => path == "index" ? index : throw new InvalidOperationException(),
            path => path == "sources" ? bytes : throw new InvalidOperationException(), output));
        Assert.Contains("Ink.exe", output.ToString());
        Assert.Contains("Observed", output.ToString());
        Assert.Throws<ArgumentException>(() => UnconventionalCommands.Run(["index", "corroborate", "index"]));
    }
}
