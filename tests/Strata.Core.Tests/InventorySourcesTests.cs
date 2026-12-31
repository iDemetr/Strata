using CORE.Indexing;
using CORE.Plugins.Library;
using CORE.Plugins.Sources;
using CORE.Library;
using CORE.Modules;
using CORE.Plugins.Configuration;
using System.Text.Json;
using System.Security.Cryptography;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InventorySourcesTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(20);

    private sealed class FictionTopology(string mount) : IVolumeTopologySource
    {
        public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) =>
            new([new("fiction-volume", [mount])], []);
    }

    [Fact]
    public void CliVerificationMergesOnlyCurrentProofAndReplayCannotTransferIt()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        var folder = fixture.DirectoryAt("apps/Editor");
        fixture.Write("apps/Editor/Editor.exe", "fictional original"u8.ToArray());
        fixture.Write("apps/Editor/AppxManifest.xml", "<Package><Identity Name='Editor'/></Package>"u8.ToArray());
        var exe = fixture.PathFor("apps/Editor/Editor.exe");
        var manifest = fixture.PathFor("apps/Editor/AppxManifest.xml");
        var catalog = fixture.FileAt("catalog.json");
        CatalogStore.Initialize(catalog);
        CatalogStore.Add(catalog, folder, "Editor.exe");
        var db = fixture.FileAt("index.sqlite");
        var observations = fixture.FileAt("observations.json");
        var mount = Path.GetPathRoot(root)!;
        var modules = ModuleRegistry.CreateBundled(PluginSettings.Current, new FictionTopology(mount),
            (m, id) => m == mount && id == "fiction-volume");
        using var output = new StringWriter();
        Assert.True(InventoryCommands.Run(["index", "inventory", db, "--root", root, "--catalog", catalog,
            "--verify-catalog", "--observations", observations], modules, output));
        using var first = JsonDocument.Parse(output.ToString());
        static JsonElement Copy(JsonDocument doc) => doc.RootElement.GetProperty("report").GetProperty("cards")
            .EnumerateArray().Single(c => c.GetProperty("kind").GetString() == "CatalogCopy")
            .GetProperty("instances")[0];
        var copy = Copy(first);
        Assert.Equal("Verified", copy.GetProperty("state").GetString());
        Assert.Equal(exe, copy.GetProperty("mainExecutable").GetString());
        Assert.Contains(copy.GetProperty("evidence").EnumerateArray(), e => e.GetProperty("source").GetString() == manifest);

        using var replayOutput = new StringWriter();
        Assert.True(InventoryCommands.Run(["index", "inventory-report", db, observations, "--catalog", catalog], modules, replayOutput));
        using var replay = JsonDocument.Parse(replayOutput.ToString());
        Assert.Equal("IdentityNotReverified", Copy(replay).GetProperty("state").GetString());

        // The only modified file is the registered fictional fixture.
        File.WriteAllText(fixture.PathFor("apps/Editor/Editor.exe"), "fictional replacement with different length");
        using var replacedOutput = new StringWriter();
        Assert.True(InventoryCommands.Run(["index", "inventory", db, "--root", root, "--catalog", catalog,
            "--verify-catalog"], modules, replacedOutput));
        using var replaced = JsonDocument.Parse(replacedOutput.ToString());
        Assert.Equal("IdentityNotReverified", Copy(replaced).GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, Copy(replaced).GetProperty("mainExecutable").ValueKind);
    }

    [Fact]
    public void CliVerificationKeepsSiblingCopiesAndSharedObservationSeparate()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        var suite = fixture.DirectoryAt("apps/Suite");
        fixture.DirectoryAt("apps/Suite/bin");
        fixture.Write("apps/Suite/bin/Orbit.exe", "fictional orbit"u8.ToArray());
        fixture.Write("apps/Suite/bin/Comet.exe", "fictional comet"u8.ToArray());
        var orbit = fixture.PathFor("apps/Suite/bin/Orbit.exe");
        var comet = fixture.PathFor("apps/Suite/bin/Comet.exe");
        var catalog = fixture.FileAt("catalog.json");
        CatalogStore.Initialize(catalog);
        var first = CatalogStore.Add(catalog, suite, Path.Combine("bin", "Orbit.exe"), "Orbit");
        var second = CatalogStore.Add(catalog, suite, Path.Combine("bin", "Comet.exe"), "Comet");
        var db = fixture.FileAt("index.sqlite");
        var observations = fixture.FileAt("observations.json");
        var mount = Path.GetPathRoot(root)!;
        var modules = ModuleRegistry.CreateBundled(PluginSettings.Current, new FictionTopology(mount),
            (m, id) => m == mount && id == "fiction-volume");
        using var output = new StringWriter();
        Assert.True(InventoryCommands.Run(["index", "inventory", db, "--root", root, "--catalog", catalog,
            "--verify-catalog", "--observations", observations], modules, output));
        using var report = JsonDocument.Parse(output.ToString());
        static JsonElement[] Instances(JsonDocument doc, bool copies) => doc.RootElement.GetProperty("report")
            .GetProperty("cards").EnumerateArray().Where(c => (c.GetProperty("kind").GetString() == "CatalogCopy") == copies)
            .SelectMany(c => c.GetProperty("instances").EnumerateArray()).ToArray();
        static JsonElement Copy(JsonDocument doc, Guid id) => Instances(doc, true)
            .Single(i => i.GetProperty("catalogId").GetGuid() == id);
        foreach (var (id, executable) in new[] { (first.Id, orbit), (second.Id, comet) })
        {
            var copy = Copy(report, id);
            Assert.Equal("Verified", copy.GetProperty("state").GetString());
            Assert.Equal(executable, copy.GetProperty("mainExecutable").GetString());
            Assert.Equal(executable, Assert.Single(copy.GetProperty("executables").EnumerateArray()).GetProperty("path").GetString());
        }
        var shared = Assert.Single(Instances(report, false), i => i.GetProperty("path").GetString() == Path.Combine(suite, "bin"));
        Assert.Contains(shared.GetProperty("executables").EnumerateArray(), e => e.GetProperty("path").GetString() == orbit);
        Assert.Contains(shared.GetProperty("executables").EnumerateArray(), e => e.GetProperty("path").GetString() == comet);

        using var replayOutput = new StringWriter();
        Assert.True(InventoryCommands.Run(["index", "inventory-report", db, observations, "--catalog", catalog], modules, replayOutput));
        using var replay = JsonDocument.Parse(replayOutput.ToString());
        foreach (var id in new[] { first.Id, second.Id })
        {
            var copy = Copy(replay, id);
            Assert.Equal("IdentityNotReverified", copy.GetProperty("state").GetString());
            Assert.Equal(JsonValueKind.Null, copy.GetProperty("mainExecutable").ValueKind);
            Assert.Empty(copy.GetProperty("executables").EnumerateArray());
        }
    }

    [Fact]
    public void ReplayRejectsMalformedAndNullObservations()
    {
        using var fixture = new ConfinedFixture();
        var bad = fixture.FileAt("bad.json");
        File.WriteAllText(bad, "{ \"sources\": null }");
        var modules = ModuleRegistry.CreateBundled();
        Assert.Throws<InvalidDataException>(() => InventoryCommands.Run(
            ["index", "inventory-report", fixture.PathFor("index.sqlite"), bad], modules));
        File.WriteAllText(bad, "{");
        Assert.Throws<InvalidDataException>(() => InventoryCommands.Run(
            ["index", "inventory-report", fixture.PathFor("index.sqlite"), bad], modules));
    }

    [Fact]
    public void ProgressAndCancellationUseOnlyConfinedFiles()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        fixture.Write("apps/AppxManifest.xml", "<Package><Identity Name='Fiction'/></Package>"u8.ToArray());
        var db = fixture.FileAt("index.sqlite");
        var modules = ModuleRegistry.CreateBundled();
        var phases = new List<string>();
        var initial = modules.RefreshInventory(db, [root], report: p => phases.Add(p.Phase));
        Assert.Contains("finished", phases);

        using var cancellation = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => modules.RefreshInventory(db, [root],
            report: p => { if (p.Phase == "walking") cancellation.Cancel(); },
            cancellationToken: cancellation.Token));
        Assert.Equal(initial.Index.RefreshedUtc, PathIndex.Load(db).RefreshedUtc);
        Assert.Throws<ArgumentException>(() => InventoryCommands.Run(
            ["index", "inventory-report", db, fixture.PathFor("unused.json"), "--progress"], modules));
    }

    [Fact]
    public void CanceledCollectionDoesNotReadOrCallNativeSources()
    {
        var index = new PathIndexDocument(1, [@"Q:\Fiction"], [
            new(@"Q:\Fiction\AppxManifest.xml", false, Time, Time, false, 100)
        ], [], Time);
        var native = new Native();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => InventorySources.Collect(index,
            _ => throw new InvalidOperationException(), native, true, true, cancellation.Token));
        Assert.Equal(0, native.RegistryCalls);
        Assert.Equal(0, native.PackageCalls);
    }

    [Fact]
    public void SyntheticRefreshCollectsManifestsWithoutNativeSources()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/Package");
        fixture.Write("apps/Package/AppxManifest.xml",
            "<Package><Identity Name='Fiction' Publisher='Example'/></Package>"u8.ToArray());
        var db = fixture.FileAt("index.sqlite");
        var result = InventorySources.Refresh(db, [root]);
        Assert.Equal(result.Index.RefreshedUtc, result.Observation.IndexUtc);
        Assert.Single(result.Observation.Sources);
        Assert.Empty(result.Observation.Packages);
        Assert.DoesNotContain(result.Observation.Issues, i => i.Source == "Registry" || i.Source == "WindowsPackageManager");
        Assert.Equal(result.Index.RefreshedUtc, PathIndex.Load(db).RefreshedUtc);
        Assert.Throws<ArgumentException>(() => PathIndex.ValidateObservationDestination(db, db + "-wal"));
        Assert.Throws<ArgumentException>(() => PathIndex.ValidateObservationDestination(db, db));
    }

    [Fact]
    public void CatalogProofRequiresFreshUnblockedMatchingFile()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        var exe = fixture.PathFor("apps/Editor.exe");
        byte[] bytes = "fictional executable"u8.ToArray();
        fixture.Write("apps/Editor.exe", bytes);
        var index = PathIndex.Refresh(fixture.FileAt("index.sqlite"), [root]);
        var entry = new CatalogEntry(Guid.NewGuid(), root, "Editor.exe",
            Convert.ToHexString(SHA256.HashData(bytes)), "Editor", null, null, [], false, false);
        var catalog = new ProductCatalog([], [entry]);
        Assert.Single(PathIndex.VerifyCatalog(index, catalog, _ => true));
        Assert.Empty(PathIndex.VerifyCatalog(index, catalog, _ => false));
        Assert.Empty(PathIndex.VerifyCatalog(index with { Issues = [new(root, "AccessDenied")] }, catalog, _ => true));
        var stale = index with { Entries = index.Entries.Select(e => e.Path == exe ? e with { Stale = true } : e).ToArray() };
        Assert.Empty(PathIndex.VerifyCatalog(stale, catalog, _ => true));
    }

    [Fact]
    public void CliRefreshAndReplayUseOnlyFictionalFiles()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/Editor");
        fixture.Write("apps/Editor/Editor.exe", "fictional executable"u8.ToArray());
        var catalog = fixture.FileAt("catalog.json");
        CatalogStore.Initialize(catalog);
        CatalogStore.Add(catalog, fixture.PathFor("apps/Editor"), "Editor.exe");
        var db = fixture.FileAt("index.sqlite");
        var observations = fixture.FileAt("observations.json");
        var modules = ModuleRegistry.CreateBundled();
        Assert.True(InventoryCommands.Run(["index", "inventory", db, "--root", root, "--catalog", catalog,
            "--observations", observations, "--summary"], modules));
        Assert.True(InventoryCommands.Run(["index", "inventory-report", db, observations, "--catalog", catalog,
            "--summary"], modules));
        Assert.Throws<ArgumentException>(() => InventoryCommands.Run(
            ["index", "inventory", db, "--root", root, "--verify-catalog"], modules));
        Assert.Throws<ArgumentException>(() => InventoryCommands.Run(
            ["index", "inventory", db, "--root", root, "--observations", db + "-wal"], modules));
    }

    private sealed class Native : IInventoryNativeSource
    {
        public int RegistryCalls;
        public int PackageCalls;
        public UnconventionalSource[] Registry(DateTimeOffset epoch, List<InventoryIssue> issues)
        {
            RegistryCalls++;
            return [];
        }
        public IndexedPackageRecord[] Packages(DateTimeOffset epoch, List<InventoryIssue> issues)
        {
            PackageCalls++;
            return [new("fiction", "Fiction", "1", null, "Fake", epoch, [])];
        }
    }

    [Fact]
    public void OnlyFreshUnblockedManifestsAreReadAndNativeSourcesAreOptIn()
    {
        const string root = @"Q:\Fiction";
        const string manifest = root + @"\AppxManifest.xml";
        const string blocked = root + @"\Blocked";
        var index = new PathIndexDocument(1, [root], [
            new(manifest, false, Time, Time, false, 100),
            new(blocked + @"\AppxManifest.xml", false, Time, Time, false, 100),
            new(root + @"\Old\AppxManifest.xml", false, Time, Time.AddDays(-1), true, 100),
            new(root + @"\Other.txt", false, Time, Time, false, 100)
        ], [new(blocked, "AccessDenied")], Time);
        var native = new Native();
        var reads = new List<string>();
        var result = InventorySources.Collect(index, entry =>
        {
            reads.Add(entry.Path);
            return "<Package><Identity Name='Fiction' Publisher='Example'/><Properties>discard</Properties></Package>";
        }, native, false, false);
        Assert.Equal([manifest], reads);
        Assert.Equal(0, native.RegistryCalls);
        Assert.Equal(0, native.PackageCalls);
        var source = Assert.Single(result.Sources);
        Assert.DoesNotContain("discard", source.Content);
        Assert.Equal(Time, source.ObservedUtc);
        Assert.Equal(Time, source.SourceLastWriteUtc);
    }

    [Fact]
    public void FailedReadsRemainVisibleAndNativeSourcesRunOnlyWhenSelected()
    {
        const string root = @"Q:\Fiction";
        var index = new PathIndexDocument(1, [root], [
            new(root + @"\AppxManifest.xml", false, Time, Time, false, 100)
        ], [], Time);
        var native = new Native();
        var result = InventorySources.Collect(index, _ => throw new IOException(), native, true, true);
        Assert.Equal(1, native.RegistryCalls);
        Assert.Equal(1, native.PackageCalls);
        Assert.Single(result.Packages);
        Assert.Contains(result.Issues, i => i.Reason == "ManifestUnavailableOrChanged");
    }

    [Fact]
    public void SteamNormalizationPreservesInstallFolderWhenItIsAMount()
    {
        const string steam = @"Q:\steamapps\appmanifest_42.acf";
        const string mount = @"Q:\steamapps\common\Star";
        var index = new PathIndexDocument(1, [@"Q:\", @"R:\"], [
            new(@"Q:\", true, Time, Time, false),
            new(@"Q:\steamapps", true, Time, Time, false),
            new(@"Q:\steamapps\common", true, Time, Time, false),
            new(steam, false, Time, Time, false, 100),
            new(@"R:\", true, Time, Time, false),
            new(@"R:\Star.exe", false, Time, Time, false)
        ], [], Time)
        {
            AllVolumes = true,
            Topology = new(Time, [new("library", [@"Q:\"], @"Q:\", true, Time, null),
                new("game", [@"R:\", mount], @"R:\", true, Time, null)], [])
        };
        var result = InventorySources.Collect(index, _ =>
            """ "AppState" { "appid" "42" "name" "Star Game" "installdir" "Star" } """,
            new Native(), false, false);
        var source = Assert.Single(result.Sources);
        var candidate = Assert.Single(UnconventionalEvidence.Evaluate(index, [source]).Candidates);
        Assert.Equal(mount, candidate.RecordedDirectory);
        Assert.Equal(@"R:\", candidate.Directory);
        Assert.Equal(@"R:\Star.exe", Assert.Single(candidate.Executables));
    }

    [Fact]
    public void SteamNormalizationDiscardsUnrelatedFields()
    {
        const string root = @"Q:\Fiction";
        const string steam = root + @"\steamapps\appmanifest_42.acf";
        var index = new PathIndexDocument(1, [root], [
            new(steam, false, Time, Time, false, 100),
            new(root + @"\steamapps\common\Star", true, Time, Time, false),
            new(root + @"\steamapps\common\Star\Star.exe", false, Time, Time, false)
        ], [], Time);
        var result = InventorySources.Collect(index, _ =>
            "\"AppState\" { \"appid\" \"42\" \"name\" \"Star\" \"installdir\" \"Star\" \"private\" \"discard\" }",
            new Native(), false, false);
        var source = Assert.Single(result.Sources);
        Assert.DoesNotContain("discard", source.Content);
        Assert.Equal(UnconventionalState.Observed, Assert.Single(UnconventionalEvidence.Evaluate(index, [source]).Candidates).State);
    }
}
