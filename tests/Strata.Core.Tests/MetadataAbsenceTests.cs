using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class MetadataAbsenceTests
{
    [Fact]
    public void PlainRefreshDistinguishesUnrequestedAndInvalidatedMetadata()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        fixture.Write("apps/Editor.exe", "fictional executable"u8.ToArray());
        fixture.Write("apps/Start.lnk", ShortcutReaderTests.Relative(@"Editor.exe"));
        var exe = fixture.PathFor("apps/Editor.exe");
        var link = fixture.PathFor("apps/Start.lnk");
        var db = fixture.FileAt("index.sqlite");

        var initial = PathIndex.Refresh(db, [root], metadata: false);
        Assert.All(initial.Entries, e => Assert.Null(e.Metadata));
        var fresh = PathIndex.Coverage(db).Totals.Metadata!.Fresh;
        Assert.Equal(1, fresh.ExeNotRequested);
        Assert.Equal(1, fresh.ShortcutNotRequested);
        Assert.Equal(0, fresh.ExeMissing);
        Assert.Equal(0, fresh.ShortcutMissing);
        Assert.Equal(0, fresh.ExeInvalidated);
        Assert.Equal(0, fresh.ShortcutInvalidated);

        PathIndex.EnrichFiles(db, [link]);
        var enriched = PathIndex.Load(db);
        Assert.Equal(exe, Assert.Single(enriched.Entries, e => e.Path == link).Metadata?.ShortcutTarget);
        fresh = PathIndex.Coverage(db).Totals.Metadata!.Fresh;
        Assert.Equal(1, fresh.ShortcutCollected);
        Assert.Equal(0, fresh.ShortcutNotRequested);

        // Even unchanged files lose their previously collected evidence on a plain refresh.
        var refreshed = PathIndex.Refresh(db, [root], metadata: false);
        Assert.Null(Assert.Single(refreshed.Entries, e => e.Path == link).Metadata);
        Assert.Null(Assert.Single(refreshed.Entries, e => e.Path == exe).Metadata);
        fresh = PathIndex.Coverage(db).Totals.Metadata!.Fresh;
        Assert.Equal(1, fresh.ExeNotRequested);
        Assert.Equal(1, fresh.ShortcutInvalidated);
        Assert.Equal(0, fresh.ShortcutNotRequested);
        Assert.Equal(0, fresh.ShortcutMissing);
        Assert.Equal(0, fresh.ShortcutCollected);
        Assert.Equal("ShortcutInvalidated", Assert.Single(PathIndex.ScopedPage(db, root, "Start.lnk").Entries).MetadataOutcome);
        Assert.Equal("Invalidated", Assert.Single(PathIndex.FileEvidence(db, "Start.lnk", out _)).Status);
        PathIndex.EnrichFiles(db, [link]);
        Assert.Equal("ShortcutCollected", Assert.Single(PathIndex.ScopedPage(db, root, "Start.lnk").Entries).MetadataOutcome);
        Assert.Equal(MetadataAbsence.Unknown, Assert.Single(PathIndex.Load(db).Entries, e => e.Path == link).MissingMetadata);
    }

    [Fact]
    public void SqliteModifyInvalidatesPreviouslyCollectedExecutableMetadata()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.PathFor("fictional");
        var exe = Path.Combine(root, "Editor.exe");
        var time = DateTimeOffset.UtcNow.AddMinutes(-5);
        var db = fixture.FileAt("index.sqlite");
        var document = new PathIndexDocument(1, [root],
        [
            new(root, true, null, time, false),
            new(exe, false, time, time, false, 4)
            {
                Metadata = new(new ExecutableMetadata("Editor", "Example", null, null, null), null, null)
            }
        ], [], time);
        PathIndex.WriteDatabase(db, document, null);
        Assert.Equal(1, PathIndex.Coverage(db).Totals.Metadata!.Fresh.ExeCollected);

        PathIndex.ApplyDatabase(db,
            [new(IndexChangeKind.Modify, exe, new(exe, false, time.AddMinutes(1), SizeBytes: 8))],
            time.AddMinutes(2));
        Assert.Null(Assert.Single(PathIndex.Load(db).Entries, e => e.Path == exe).Metadata);
        var fresh = PathIndex.Coverage(db).Totals.Metadata!.Fresh;
        Assert.Equal(1, fresh.ExeInvalidated);
        Assert.Equal(0, fresh.ExeNotRequested);
        Assert.Equal(0, fresh.ExeMissing);
        Assert.Equal(0, fresh.ExeCollected);
    }
}
