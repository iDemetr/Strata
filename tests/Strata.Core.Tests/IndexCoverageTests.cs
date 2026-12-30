using System.Text.Json;
using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexCoverageTests
{
    private sealed class FictionalVolumes(string root) : IVolumeRootSource, IPathIndexSource
    {
        public string[] GetRoots() => [root];
        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            if (path == root) return [new(Path.Combine(root, "Documents"), true, null)];
            if (path == Path.Combine(root, "Documents"))
                return [new(Path.Combine(path, "notes.txt"), false, null, SizeBytes: 12)];
            throw new DirectoryNotFoundException();
        }
    }

    [Fact]
    public void AllVolumesIncludesNonstandardRootsAndPersonalFiles()
    {
        var root = Path.GetFullPath("fictional-volume");
        var source = new FictionalVolumes(root);
        var index = PathIndex.BuildAllVolumes(source, source, now: DateTimeOffset.UnixEpoch);
        var report = PathIndex.Coverage(index);
        Assert.True(report.AllVolumes);
        Assert.Equal(root, Assert.Single(report.Roots).Root);
        Assert.Equal(12, Assert.Single(report.Totals.Roles).Fresh.KnownBytes);
        Assert.Equal("Personal", Assert.Single(report.Totals.Roles).Role);
    }

    private static PathIndexDocument Example(string root)
    {
        var nested = Path.Combine(root, "portable");
        var saves = Path.Combine(root, "Saved Games");
        var denied = Path.Combine(root, "denied");
        var time = DateTimeOffset.UnixEpoch.AddDays(10);
        return new(1, [root, nested],
        [
            new(root, true, null, time, false),
            new(nested, true, null, time, false),
            new(Path.Combine(nested, "editor.EXE"), false, null, time, false, 10)
                { Metadata = new(new ExecutableMetadata("Editor", null, null, null, null), null, null) },
            new(Path.Combine(root, "link.lnk"), false, null, time, false, null)
                { Metadata = new(null, Path.Combine(nested, "editor.EXE"), null) },
            new(saves, true, null, time, false),
            new(Path.Combine(saves, "slot.sav"), false, null, time, false, 20),
            new(denied, true, null, time, false),
            new(Path.Combine(denied, "old.dat"), false, null, time, true, 7),
            new(Path.Combine(denied, "unknown.dat"), false, null, time, true)
        ], [new(denied, "AccessDenied")], time) { AllVolumes = true };
    }

    [Fact]
    public void ReportsDisjointRootsAndSeparatesEvidenceFromScope()
    {
        // Lexical fictional paths only. No filesystem operations.
        var root = Path.GetFullPath("fictional-unusual-root");
        var document = PathIndex.ConfigureJournal(Example(root), [Path.Combine(root, "portable")],
            TimeSpan.FromDays(3), DateTimeOffset.UnixEpoch.AddDays(10));
        var report = PathIndex.Coverage(document);
        Assert.True(report.AllVolumes);
        Assert.Equal("SelectedRoots", report.Scope);
        Assert.Equal(3, report.Totals.Fresh.Files);
        Assert.Equal(2, report.Totals.Stale.Files);
        Assert.Equal(30, report.Totals.Fresh.KnownBytes);
        Assert.Equal(7, report.Totals.Stale.KnownBytes);
        Assert.Equal(1, report.Totals.Fresh.UnknownSizeFiles);
        Assert.Equal(1, report.Totals.Stale.UnknownSizeFiles);
        Assert.Equal(1, report.Totals.Fresh.ExeFiles);
        Assert.Equal(1, report.Totals.Fresh.PeMetadataFiles);
        Assert.Equal(1, report.Totals.Fresh.ShortcutFiles);
        Assert.Equal(1, report.Totals.Fresh.ShortcutTargets);
        Assert.Equal(3, report.Totals.EnumeratedDirectories);
        Assert.Equal(3, report.Roots.Single(r => r.Root == root).Totals.Fresh.Files +
            report.Roots.Single(r => r.Root == Path.Combine(root, "portable")).Totals.Fresh.Files);
        Assert.Equal(20, report.Totals.Roles.Single(r => r.Role == "Save").Fresh.KnownBytes);
        Assert.Contains(report.Issues, i => i.Reason == "AccessDenied");
        Assert.Contains(Path.Combine(root, "denied"), report.PathGaps);
        Assert.True(report.Journal.Configured);
        Assert.Equal("NotAssessed", report.Journal.Monitoring);

        var ancestor = Path.GetDirectoryName(root)!;
        Assert.Equal("Partial", PathIndex.Coverage(document, ancestor).Scope);
        var outside = Path.Combine(ancestor, "fictional-outside");
        var missing = PathIndex.Coverage(document, outside);
        Assert.Equal("OutsideSelectedRoots", missing.Scope);
        Assert.Empty(missing.Roots);
        Assert.Contains(outside, missing.PathGaps);
        var absent = Path.Combine(root, "unobserved");
        Assert.Contains(absent, PathIndex.Coverage(document, absent).PathGaps);
        var portable = PathIndex.Coverage(document, Path.Combine(root, "portable"));
        Assert.Equal("WithinSelectedRoot", portable.Scope);
        Assert.Equal(1, portable.Totals.Fresh.Files);
    }

    [Fact]
    public void SqliteMatchesMemoryForWholeAndScopedReports()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.PathFor("fictional-Луна");
        var document = Example(root);
        var database = fixture.FileAt("index.sqlite");
        PathIndex.WriteDatabase(database, document, null);
        foreach (var scope in new string?[] { null, root, Path.Combine(root, "portable"),
                     Path.Combine(root, "portable").ToUpperInvariant(),
                     Path.Combine(root, "denied"), Path.GetDirectoryName(root),
                     Path.Combine(fixture.Root, "outside"), Path.Combine(root, "missing") })
        {
            var memory = PathIndex.Coverage(document, scope);
            var sqlite = PathIndex.Coverage(database, scope);
            Assert.Equal(JsonSerializer.Serialize(memory), JsonSerializer.Serialize(sqlite));
        }
    }

    [Fact]
    public void RejectsRelativeScopeAndReportsLexicalRoleEvidence()
    {
        var document = Example(Path.GetFullPath("fictional-root"));
        Assert.Throws<ArgumentException>(() => PathIndex.Coverage(document, "relative"));
        var explanation = StorageRoles.Explain(Path.Combine("fictional", "Documents", "notes.tmp"));
        Assert.Equal("Personal", explanation.Role);
        Assert.Contains("Documents", explanation.Reason);
    }
}
