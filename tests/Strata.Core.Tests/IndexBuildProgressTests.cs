using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexBuildProgressTests
{
    private sealed class SyntheticSource(string root) : IPathIndexSource
    {
        public IReadOnlyList<IndexNode> ReadDirectory(string path) => path == root
            ? [new(Path.Combine(root, "file.txt"), false, null), new(Path.Combine(root, "sub"), true, null)]
            : [];
    }

    [Fact]
    public void WalkingReportsAggregateCountsAndCanBeCanceled()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.PathFor("fictional");
        var reports = new List<PathIndexProgress>();
        var result = PathIndex.Build([root], new SyntheticSource(root), null, null, null, reports.Add, default);
        Assert.Equal(3, result.Entries.Length);
        Assert.Equal("walking", reports[0].Phase);
        Assert.Equal("validating", reports[^1].Phase);
        Assert.Equal(2L, reports[^1].Directories);
        Assert.Equal(1L, reports[^1].Files);

        using var cancellation = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => PathIndex.Build([root], new SyntheticSource(root),
            null, null, null, _ => cancellation.Cancel(), cancellation.Token));
    }

    [Fact]
    public void CancelWhileLoadingPreviousIndexPreservesDatabase()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("fictional");
        var document = PathIndex.Build([root], new SyntheticSource(root));
        var path = fixture.FileAt("existing.sqlite");
        PathIndex.WriteDatabase(path, document, null);
        var previous = PathIndex.ReadDatabase(path, out var revision);
        using var cancellation = new CancellationTokenSource();
        var phases = new List<string>();
        Assert.Throws<OperationCanceledException>(() => PathIndex.Refresh(path, [root], false, p =>
        {
            phases.Add(p.Phase);
            if (p.Phase == "loading" && p.LoadedEntries == 1) cancellation.Cancel();
        }, cancellation.Token));
        Assert.DoesNotContain("walking", phases);
        var actual = PathIndex.ReadDatabase(path, out var actualRevision);
        Assert.Equal(revision, actualRevision);
        Assert.Equal(previous.Entries, actual.Entries);
    }

    [Fact]
    public void CancelDuringSqliteWriteRollsBackExistingAndRemovesNewDatabase()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.PathFor("fictional");
        var document = PathIndex.Build([root], new SyntheticSource(root));
        var path = fixture.FileAt("existing.sqlite");
        PathIndex.WriteDatabase(path, document, null);
        var previous = PathIndex.ReadDatabase(path, out var revision);
        var changed = document with { Entries = document.Entries.Select(e => e with { Stale = true }).ToArray() };
        using var cancellation = new CancellationTokenSource();
        var progress = new IndexBuildProgress(p => { if (p.SavedEntries == 1) cancellation.Cancel(); }, cancellation.Token);
        Assert.Throws<OperationCanceledException>(() => PathIndex.WriteDatabase(path, changed, revision, previous, progress));
        var actual = PathIndex.ReadDatabase(path, out var actualRevision);
        Assert.Equal(revision, actualRevision);
        Assert.Equal(previous.Entries, actual.Entries);

        var newPath = fixture.FileAt("new.sqlite");
        using var newCancellation = new CancellationTokenSource();
        var newProgress = new IndexBuildProgress(p => { if (p.SavedEntries == 1) newCancellation.Cancel(); }, newCancellation.Token);
        Assert.Throws<OperationCanceledException>(() => PathIndex.WriteDatabase(newPath, document, null, progress: newProgress));
        Assert.False(File.Exists(fixture.PathFor("new.sqlite")));
    }
}
