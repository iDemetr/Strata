using CORE.Plugins.Installations;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallerProcessIdentityTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch.AddDays(1);

    private sealed class Replay
    {
        internal readonly InstallerTraceSessionState State = new(
            new InstallerTraceEvidence(new(10, Start.AddSeconds(-10), "fictional"), Start), Start);

        internal void Event(int id, byte version, int second, Dictionary<string, ulong> fields)
        {
            var header = new Native.Header
            {
                Provider = Native.ProcessProvider,
                Timestamp = Start.AddSeconds(second).UtcDateTime.ToFileTimeUtc(),
                Event = new Native.Descriptor { Id = (ushort)id, Version = version }
            };
            State.Decode(header, name => fields[name], _ => throw new InvalidOperationException());
        }

        internal void StartChild(int pid, int parent, ulong sequence, ulong parentSequence, int created, int observed) =>
            Event(1, 3, observed, new()
            {
                ["ProcessID"] = (ulong)pid,
                ["ParentProcessID"] = (ulong)parent,
                ["ProcessSequenceNumber"] = sequence,
                ["ParentProcessSequenceNumber"] = parentSequence,
                ["CreateTime"] = (ulong)Start.AddSeconds(created).UtcDateTime.ToFileTimeUtc()
            });

        internal void Stop(int pid, ulong sequence, int second) =>
            Event(2, 2, second, new()
            {
                ["ProcessID"] = (ulong)pid,
                ["ProcessSequenceNumber"] = sequence
            });

        internal InstallerTraceReport Finish()
        {
            State.Complete();
            State.Stop(Start.AddSeconds(20));
            return State.Report();
        }
    }

    [Fact]
    public void MatchingSequencesRetainTheTree()
    {
        var r = new Replay();
        r.StartChild(11, 10, 101, 100, 1, 2);
        r.StartChild(12, 11, 102, 101, 3, 4);
        r.Stop(12, 102, 5);
        r.Stop(11, 101, 6);
        r.Stop(10, 100, 7);
        var report = r.Finish();
        Assert.Equal("Stopped", report.Status);
        Assert.Empty(report.Gaps);
        Assert.Equal(3, report.Processes!.Count);
    }

    [Theory]
    [InlineData("child stop")]
    [InlineData("grandchild parent")]
    [InlineData("sibling parent")]
    [InlineData("root stop")]
    [InlineData("old child")]
    public void InconsistentIdentityDiscardsTheEntireReport(string failure)
    {
        var r = new Replay();
        r.StartChild(11, 10, 101, 100, 1, 2);
        switch (failure)
        {
            case "child stop": r.Stop(11, 999, 4); break;
            case "grandchild parent": r.StartChild(12, 11, 102, 999, 3, 4); break;
            case "sibling parent": r.StartChild(12, 10, 102, 999, 3, 4); break;
            case "root stop": r.Stop(10, 999, 4); break;
            case "old child": r.StartChild(12, 10, 102, 100, -1, 4); break;
        }
        var report = r.Finish();
        Assert.Equal("Partial", report.Status);
        Assert.NotEmpty(report.Gaps);
        Assert.Empty(report.Files);
        Assert.Empty(report.Processes!);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void DelayedStartBeforeTraceIsRejectedEvenWithoutSequences(byte version)
    {
        var r = new Replay();
        r.Event(1, version, 1, new()
        {
            ["ProcessID"] = 11, ["ParentProcessID"] = 10,
            ["CreateTime"] = (ulong)Start.AddSeconds(-1).UtcDateTime.ToFileTimeUtc()
        });
        Assert.True(r.State.HasFailed);
        Assert.Empty(r.Finish().Processes!);
    }

    [Fact]
    public void UnrelatedRecordsDoNotReadIdentityFields()
    {
        var r = new Replay();
        r.Event(1, 3, 1, new() { ["ProcessID"] = 90, ["ParentProcessID"] = 80 });
        r.Event(2, 2, 2, new() { ["ProcessID"] = 90 });
        r.StartChild(11, 10, 101, 100, 3, 4);
        r.Stop(11, 101, 5);
        r.Stop(10, 100, 6);
        var report = r.Finish();
        Assert.Equal("Stopped", report.Status);
        Assert.Empty(report.Gaps);
    }

    [Theory]
    [InlineData("before parent creation")]
    [InlineData("after event timestamp")]
    [InlineData("duplicate active sequence")]
    [InlineData("duplicate retired sequence")]
    public void ImpossibleCreationOrReusedSequenceDiscardsTheEntireReport(string failure)
    {
        var r = new Replay();
        r.StartChild(11, 10, 101, 100, 5, 8);
        switch (failure)
        {
            case "before parent creation": r.StartChild(12, 11, 102, 101, 4, 9); break;
            case "after event timestamp": r.StartChild(12, 11, 102, 101, 11, 9); break;
            case "duplicate active sequence": r.StartChild(12, 10, 101, 100, 6, 9); break;
            case "duplicate retired sequence":
                r.Stop(11, 101, 9);
                r.StartChild(12, 10, 101, 100, 10, 11);
                break;
        }
        Assert.True(r.State.HasFailed);
        var report = r.Finish();
        Assert.Equal("Partial", report.Status);
        Assert.NotEmpty(report.Gaps);
        Assert.Empty(report.Files);
        Assert.Empty(report.Processes!);
    }

    [Fact]
    public void GrandchildMayBeCreatedBeforeDelayedParentEvent()
    {
        var r = new Replay();
        r.StartChild(11, 10, 101, 100, 2, 8);
        r.StartChild(12, 11, 102, 101, 4, 9);
        r.Stop(12, 102, 10);
        r.Stop(11, 101, 11);
        r.Stop(10, 100, 12);
        var report = r.Finish();
        Assert.Equal("Stopped", report.Status);
        Assert.Empty(report.Gaps);
        Assert.Equal(3, report.Processes!.Count);
    }
}
