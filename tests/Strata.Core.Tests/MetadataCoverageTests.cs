using System.Text.Json;
using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class MetadataCoverageTests
{
    private static PathIndexDocument Example(string root)
    {
        var time = DateTimeOffset.UnixEpoch.AddDays(1);
        var target = Path.Combine(root, "Main.exe");
        IndexEntry File(string name, IndexMetadata? metadata, bool stale = false) =>
            new(Path.Combine(root, name), false, null, time, stale, 1) { Metadata = metadata };
        return new(1, [root],
        [
            new(root, true, null, time, false),
            File("Main.exe", new(new ExecutableMetadata("Main", null, null, null, null), null, null)),
            File("Missing.EXE", null),
            File("Unavailable.exe", new(null, null, "PeUnavailable")),
            File("Empty.exe", new(null, null, "PeEmpty")),
            File("Changed.exe", new(null, null, "ChangedDuringRead")),
            File("Good.lnk", new(null, target, null)),
            File("Missing.lnk", null),
            File("Unavailable.lnk", new(null, null, "ShortcutUnavailable")),
            File("Unsupported.lnk", new(null, null, "ShortcutUnsupported")),
            File("Large.lnk", new(null, null, "ShortcutTooLarge")),
            File("Changed.lnk", new(null, null, "ChangedDuringRead")),
            File("Conflict.lnk", new(null, null, "ShortcutConflict")
                { Conflict = new(target, Path.Combine(root, "Other.exe")) }, true),
            File("Old.exe", null, true),
            File("notes.txt", null)
        ], [], time);
    }

    [Fact]
    [Trait("Requirement", "COV-2")]
    public void CountsEachSavedOutcomeWithoutInferringRequests()
    {
        var root = Path.GetFullPath("fictional-metadata");
        var report = PathIndex.Coverage(Example(root));
        var metadata = Assert.IsType<MetadataCoverage>(report.Totals.Metadata);
        Assert.Equal(new MetadataCounts(1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0), metadata.Fresh);
        Assert.Equal(new MetadataCounts(0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1), metadata.Stale);
        Assert.Equal(5, report.Totals.Fresh.ExeFiles);
        Assert.Equal(1, report.Totals.Fresh.PeMetadataFiles);
        Assert.Equal(6, report.Totals.Fresh.ShortcutFiles);
        Assert.Equal(1, report.Totals.Fresh.ShortcutTargets);
        Assert.Equal(metadata, Assert.Single(report.Roots).Totals.Metadata);
        var roles = report.Totals.Roles;
        Assert.Equal(roles.Select(r => r.Role).Order(StringComparer.OrdinalIgnoreCase), roles.Select(r => r.Role));
        Assert.Equal(metadata.Fresh.ExeCollected, roles.Sum(r => r.Metadata!.Fresh.ExeCollected));
        Assert.Equal(metadata.Stale.ShortcutConflict, roles.Sum(r => r.Metadata!.Stale.ShortcutConflict));
        var missing = PathIndex.Coverage(Example(root), Path.Combine(root, "Missing.EXE"));
        Assert.Equal(1, missing.Totals.Metadata!.Fresh.ExeMissing);
        Assert.Equal(0, missing.Totals.Metadata.Fresh.ExeCollected);
    }

    [Fact]
    [Trait("Requirement", "COV-2")]
    public void PageOutcomesAccountForEveryCoverageBucket()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.PathFor("fictional");
        var document = Example(root);
        var database = fixture.FileAt("index.sqlite");
        PathIndex.WriteDatabase(database, document, null);
        var metadata = PathIndex.Coverage(database).Totals.Metadata!;
        foreach (var freshness in new[] { IndexFreshness.Fresh, IndexFreshness.Stale })
        {
            var page = PathIndex.ScopedPage(database, root, freshness: freshness);
            var expected = freshness == IndexFreshness.Fresh ? metadata.Fresh : metadata.Stale;
            foreach (var bucket in typeof(MetadataCounts).GetProperties())
                Assert.Equal((long)bucket.GetValue(expected)!, page.Entries.LongCount(e => e.MetadataOutcome == bucket.Name));
            Assert.All(page.Entries.Where(e => e.IsDirectory || e.Path.EndsWith(".txt")),
                e => Assert.Null(e.MetadataOutcome));
        }
    }

    [Fact]
    [Trait("Requirement", "COV-2")]
    public void SqliteMatchesMemoryForScopedAndWholeReports()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.PathFor("fictional");
        var document = Example(root);
        var database = fixture.FileAt("index.sqlite");
        PathIndex.WriteDatabase(database, document, null);
        foreach (var scope in new string?[] { null, root, Path.Combine(root, "Conflict.lnk"),
                     Path.Combine(root, "Changed.exe"), Path.Combine(fixture.Root, "outside") })
            Assert.Equal(JsonSerializer.Serialize(PathIndex.Coverage(document, scope)),
                JsonSerializer.Serialize(PathIndex.Coverage(database, scope)));
    }
}
