using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class EventContinuityTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch.AddDays(10);
    private static DateTimeOffset At(int hour) => Start.AddHours(hour);

    private static PathIndexDocument Example(string root) => new(1, [root],
    [
        new(root, true, null, Start, false),
        new(Path.Combine(root, "old.dat"), false, null, Start, false, 7)
    ], [], Start);

    private static ContinuityObservation Listing(string root, int hour, string file) =>
        new(root, "fictional-volume", At(hour), ContinuityKind.Listing,
            [new(root, true, null), new(Path.Combine(root, file), false, null, SizeBytes: 9)]);

    [Fact]
    public void DisconnectAndReconnectReconcilesCurrentViewWithoutInventingChanges()
    {
        var root = Path.GetFullPath("fictional-continuity");
        var index = Example(root);
        var report = PathIndex.ReplayContinuity(index, root,
        [
            Listing(root, 0, "old.dat"),
            new(root, "fictional-volume", At(1), ContinuityKind.Monitoring, SinceUtc: At(0)),
            new(root, "fictional-volume", At(2), ContinuityKind.Unavailable),
            Listing(root, 4, "new.dat")
        ], At(4));
        Assert.Equal(2, report.Gaps.Length);
        Assert.Equal("ContinuityUnassessed", report.Gaps[0].Reason);
        var gap = report.Gaps[1];
        Assert.Equal(At(2), gap.FromUtc);
        Assert.Equal(At(4), gap.UntilUtc);
        Assert.Equal("SourceUnavailable", gap.Reason);
        Assert.Contains(report.Projection.Entries, e => e.Path == Path.Combine(root, "new.dat") && !e.Stale);
        Assert.DoesNotContain(report.Projection.Entries, e => e.Path == Path.Combine(root, "old.dat"));
        Assert.Empty(report.RetainedJournal);
        Assert.Contains(index.Entries, e => e.Path == Path.Combine(root, "old.dat"));
    }

    [Fact]
    public void FailedReconciliationPreservesStaleEvidenceAndSilenceIsUnassessed()
    {
        var root = Path.GetFullPath("fictional-continuity");
        var index = Example(root);
        var report = PathIndex.ReplayContinuity(index, root,
            [new(root, "fictional-volume", At(2), ContinuityKind.Unavailable)], At(5));
        Assert.All(report.Projection.Entries, e => Assert.True(e.Stale));
        Assert.All(report.Projection.Entries, e => Assert.Equal(Start, e.LastSeenUtc));
        Assert.Equal("SourceUnavailable", report.Gaps.Last().Reason);
        Assert.Equal(At(5), report.Gaps.Last().UntilUtc);
        var silent = PathIndex.ReplayContinuity(index, root, [], At(3));
        Assert.Equal("ContinuityUnassessed", Assert.Single(silent.Gaps).Reason);
        Assert.All(silent.Projection.Entries, e => Assert.True(e.Stale));
    }

    [Fact]
    public void MonitoringDoesNotExtendBeyondItsAttestedInterval()
    {
        var root = Path.GetFullPath("fictional-continuity");
        var report = PathIndex.ReplayContinuity(Example(root), root,
        [
            Listing(root, 0, "old.dat"),
            new(root, "fictional-volume", At(2), ContinuityKind.Monitoring, SinceUtc: At(0))
        ], At(4));
        Assert.Equal(At(2), Assert.Single(report.Gaps).FromUtc);
        Assert.True(Assert.Single(report.Projection.Entries, e => !e.IsDirectory).Stale);
    }

    [Fact]
    public void MissedChangesRequireCompleteListingAndIdentityCannotChange()
    {
        var root = Path.GetFullPath("fictional-continuity");
        var index = Example(root);
        Assert.Throws<ArgumentException>(() => PathIndex.ReplayContinuity(index, root,
        [
            new(root, "first", At(0), ContinuityKind.Unavailable),
            new(root, "replacement", At(1), ContinuityKind.Listing, [new(root, true, null)])
        ], At(1)));
        Assert.Throws<ArgumentException>(() => PathIndex.ReplayContinuity(index, root,
        [
            new(root, "first", At(1), ContinuityKind.Listing,
                [new(Path.Combine(root, "orphan.dat"), false, null)])
        ], At(1)));
        Assert.Throws<InvalidOperationException>(() => PathIndex.ReplayContinuity(index, root,
        [
            new(root, "first", At(1), ContinuityKind.ChangesLost),
            new(root, "first", At(2), ContinuityKind.ChangesCollected,
                Changes: [new(IndexChangeKind.Delete, Path.Combine(root, "old.dat"))], SinceUtc: At(0))
        ], At(2)));
    }

    [Fact]
    public void DetailedJournalIsSelectiveAndExpiresAtAssessmentTime()
    {
        var root = Path.GetFullPath("fictional-continuity");
        var index = PathIndex.ConfigureJournal(Example(root), [Path.Combine(root, "selected")],
            TimeSpan.FromHours(2), Start);
        var selected = Path.Combine(root, "selected");
        var report = PathIndex.ReplayContinuity(index, root,
        [
            new(root, "fictional-volume", At(0), ContinuityKind.Listing,
                [new(root, true, null), new(selected, true, null)]),
            new(root, "fictional-volume", At(1), ContinuityKind.ChangesCollected, Changes:
            [
                new(IndexChangeKind.Create, Path.Combine(selected, "one.dat"), new(Path.Combine(selected, "one.dat"), false, null)),
                new(IndexChangeKind.Create, Path.Combine(root, "other.dat"), new(Path.Combine(root, "other.dat"), false, null))
            ], SinceUtc: At(0))
        ], At(2));
        Assert.Equal(Path.Combine(selected, "one.dat"), Assert.Single(report.RetainedJournal).Path);
        var expired = PathIndex.ReplayContinuity(index, root,
        [
            new(root, "fictional-volume", At(0), ContinuityKind.Listing,
                [new(root, true, null), new(selected, true, null)]),
            new(root, "fictional-volume", At(1), ContinuityKind.ChangesCollected,
                Changes: [new(IndexChangeKind.Create, Path.Combine(selected, "one.dat"),
                    new(Path.Combine(selected, "one.dat"), false, null))], SinceUtc: At(0))
        ], At(3));
        Assert.Empty(expired.RetainedJournal);
        Assert.Empty(expired.Projection.Journal!.Entries);
    }
}
