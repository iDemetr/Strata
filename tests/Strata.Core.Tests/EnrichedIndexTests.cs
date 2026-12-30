using System.Text.Json;
using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class EnrichedIndexTests
{
    [Fact]
    public void ExplicitEnrichmentPersistsBothCandidatesAndRejectsChangedInputs()
    {
        using var sandbox = new ConfinedFixture();
        var root = sandbox.DirectoryAt("apps");
        var suite = sandbox.DirectoryAt("apps/Suite");
        sandbox.Write("apps/Suite/Suite.exe", "fictional app"u8.ToArray());
        var link = sandbox.FileAt("apps/Start.lnk");
        var local = ShortcutReaderTests.Local(sandbox.PathFor("apps/Old/Suite.exe"));
        var relative = ShortcutReaderTests.Relative(@"Suite\Suite.exe");
        local[20] = 0x8a;
        sandbox.Write("apps/Start.lnk", [.. local[..^4], .. relative[76..]]);
        var path = sandbox.FileAt("index.sqlite");
        var original = PathIndex.Refresh(path, [root]);
        Assert.True(IndexCommands.Run(["index", "enrich", path, link]));
        var loaded = PathIndex.Load(path);
        Assert.Equal(original.RefreshedUtc, loaded.RefreshedUtc);
        var item = Assert.Single(PathIndex.FileEvidence(path, "Start", out _), e => e.Path == link);
        Assert.Equal("ShortcutConflict", item.Status);
        Assert.Contains(item.Reasons, r => r.Contains("TargetNotIndexed"));
        Assert.Contains(item.Reasons, r => r.Contains("IndexedPathMatch"));
        var candidate = Assert.Single(IndexedRecognition.Recommend(loaded, suite).Alternatives);
        Assert.Contains(candidate.Reasons, r => r.Contains("Conflicting shortcut candidate"));
        Assert.DoesNotContain(candidate.Reasons, r => r.Contains("Shortcut references this path"));
        var bytes = File.ReadAllBytes(path);
        sandbox.MoveDirectory("apps/Suite", "apps/Moved");
        Assert.Throws<IOException>(() => PathIndex.EnrichFiles(path, [link, sandbox.PathFor("apps/Suite/Suite.exe")]));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Throws<InvalidOperationException>(() => PathIndex.EnrichFiles(path, [sandbox.PathFor("apps/Other.lnk")]));
        Assert.Throws<ArgumentException>(() => PathIndex.EnrichFiles(path, ["relative.exe"]));
    }

    [Fact]
    public void MetadataIsOptInAndReferencesOnlyTheExactObservedPath()
    {
        using var sandbox = new ConfinedFixture();
        var root = sandbox.DirectoryAt("apps");
        var folder = sandbox.DirectoryAt("apps/Orbit");
        sandbox.DirectoryAt("apps/Other");
        sandbox.Write("apps/Orbit/Orbit.exe", "fictional client"u8.ToArray());
        sandbox.Write("apps/Other/Orbit.exe", "same name only"u8.ToArray());
        sandbox.Write("apps/Start.lnk", ShortcutReaderTests.Relative(@"Orbit\Orbit.exe", "--ignored"));
        sandbox.Write("apps/Missing.lnk", ShortcutReaderTests.Relative(@"Missing\Orbit.exe"));
        sandbox.Write("apps/Bad.lnk", [1, 2]);
        sandbox.Write("apps/Large.lnk", new byte[IndexMetadata.MaxShortcutBytes + 1]);
        var path = sandbox.FileAt("index.sqlite");
        Assert.All(PathIndex.Refresh(path, [root]).Entries, e => Assert.Null(e.Metadata));
        Assert.Throws<ArgumentException>(() => IndexCommands.Run(["index", "build", path, "--all-volumes", "--metadata"]));
        Assert.True(IndexCommands.Run(["index", "build", path, root, "--metadata"]));
        var saved = PathIndex.Load(path);
        Assert.DoesNotContain("--ignored", JsonSerializer.Serialize(saved));
        var evidence = IndexedRecognition.Evidence(saved, "").ToDictionary(e => e.Path);
        Assert.Equal("IndexedPathMatch", evidence[sandbox.PathFor("apps/Start.lnk")].Status);
        Assert.Equal("TargetNotIndexed", evidence[sandbox.PathFor("apps/Missing.lnk")].Status);
        Assert.Equal("ShortcutUnsupported", evidence[sandbox.PathFor("apps/Bad.lnk")].Status);
        Assert.Equal("ShortcutTooLarge", evidence[sandbox.PathFor("apps/Large.lnk")].Status);
        Assert.Equal("PeEmpty", evidence[sandbox.PathFor("apps/Orbit/Orbit.exe")].Status);
        Assert.DoesNotContain(evidence[sandbox.PathFor("apps/Other/Orbit.exe")].Reasons, r => r.Contains("Start.lnk"));
        sandbox.MoveDirectory("apps/Orbit", "apps/Moved");
        var offline = IndexedRecognition.Recommend(PathIndex.Load(path), folder);
        Assert.Contains(Assert.Single(offline.Alternatives).Reasons, r => r.Contains("Start.lnk"));
        Assert.True(IndexCommands.Run(["index", "evidence", path, "Start.lnk"]));
        var stale = PathIndex.Apply(saved, [new(IndexChangeKind.Offline, folder)]);
        Assert.Equal("TargetStaleOrIncomplete", Assert.Single(IndexedRecognition.Evidence(stale, "Start.lnk")).Status);
    }

    [Fact]
    public void LegacyImportPreservesInputAndRejectsAnExistingDestination()
    {
        using var sandbox = new ConfinedFixture();
        var observed = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        var index = new PathIndexDocument(1, [root], [new(root, true, null, observed, false)], [], observed);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Format = "Strata.PathIndex", Index = index });
        sandbox.Write("legacy.json", bytes);
        var source = sandbox.PathFor("legacy.json");
        var destination = sandbox.FileAt("import.sqlite");
        Assert.True(IndexCommands.Run(["index", "import", source, destination]));
        Assert.Equal(index.Entries, PathIndex.Load(destination).Entries);
        Assert.Equal(index.Entries, PathIndex.Load(source).Entries);
        Assert.Throws<IOException>(() => PathIndex.ImportJson(source, destination));
        Assert.Throws<InvalidDataException>(() => PathIndex.Save(source, index));
        Assert.Equal(bytes, File.ReadAllBytes(source));
        Assert.Equal(index.Entries, PathIndex.Load(destination).Entries);
    }

    [Fact]
    public void SavedPeEvidenceDoesNotBreakATieOrSurviveAnUnverifiedChange()
    {
        using var sandbox = new ConfinedFixture();
        var path = sandbox.FileAt("index.sqlite");
        const string root = @"Q:\Fiction";
        const string folder = root + @"\Orbit";
        const string exe = folder + @"\Orbit64.exe";
        var now = DateTimeOffset.UnixEpoch;
        var index = new PathIndexDocument(1, [root], [new(root, true, null, now, false),
            new(folder, true, null, now, false),
            new(exe, false, now, now, false) { Metadata = new(new("Orbit", "Acme", "Orbit64.exe", "1.2", "1"), null, null) },
            new(folder + @"\Orbit86.exe", false, now, now, false),
            new(root + @"\Start.lnk", false, now, now, false) { Metadata = new(null, exe, null) }], [], now);
        PathIndex.Save(path, index);
        var loaded = PathIndex.Load(path);
        var match = Assert.Single(IndexedRecognition.Evidence(loaded, "Acme"));
        Assert.Equal(exe, match.Path);
        Assert.Contains(match.Reasons, r => r.Contains("product matches folder"));
        var ranked = IndexedRecognition.Recommend(loaded, folder);
        Assert.True(ranked.Tied);
        Assert.Null(ranked.RecommendedTarget);
        var review = Assert.Single(IndexedRecognition.Build(loaded), r => r.Path == folder);
        Assert.Contains(Assert.Single(review.Executables, e => e.Path == exe).Evidence, r => r.Contains("Acme"));
        var changed = PathIndex.Apply(loaded, [new(IndexChangeKind.Modify, exe, new(exe, false, now)),
            new(IndexChangeKind.Move, root + @"\Start.lnk", Destination: root + @"\Other.lnk")]);
        Assert.All(changed.Entries, e => Assert.Null(e.Metadata));
    }
}
