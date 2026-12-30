using CORE.Plugins.Installations;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallerObjectReuseTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;

    private sealed class Replay
    {
        private readonly InstallerTraceSessionState state =
            new(new InstallerTraceEvidence(new(10, Start, "fictional setup"), Start), Start);

        internal void Event(ushort id, int second, uint pid, Dictionary<string, ulong> values, string path = "")
        {
            var header = new Native.Header
            {
                Provider = Native.FileProvider,
                Event = new Native.Descriptor { Id = id, Version = 1 },
                Timestamp = Start.AddSeconds(second).UtcDateTime.ToFileTimeUtc(),
                ProcessId = pid, ThreadId = 7
            };
            state.Decode(header, name => values[name], name =>
                path.Length > 0 && name == "FileName" ? path : throw new InvalidOperationException(name));
        }

        internal void Create(int second, uint pid, ulong irp, ulong obj, string path) =>
            Event(12, second, pid, new() { ["Irp"] = irp, ["FileObject"] = obj,
                ["IssuingThreadId"] = 7, ["CreateOptions"] = 0 }, path);

        internal void Close(int second, ulong obj) =>
            Event(14, second, 99, new() { ["FileObject"] = obj });

        internal void End(int second, ulong irp, ulong status = 0, ulong info = 2) =>
            Event(24, second, 0, new() { ["Irp"] = irp, ["Status"] = status, ["ExtraInformation"] = info });

        internal void Write(int second, ulong irp, ulong obj) =>
            Event(16, second, 10, new() { ["Irp"] = irp, ["FileObject"] = obj, ["IssuingThreadId"] = 7 });

        internal InstallerTraceReport Report() => state.Report();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReuseOrCloseBeforeCompletionCannotRestoreOldObjectPath(bool close)
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\old");
        if (close) replay.Close(2, 11);
        else replay.Create(2, 99, 2, 11, @"X:\Fiction\unrelated");
        replay.End(3, 1);
        if (!close) replay.End(4, 2);
        replay.Write(5, 3, 11);
        replay.End(6, 3);
        Assert.DoesNotContain(replay.Report().Files, f => f.Operation == "Write");
    }

    [Fact]
    public void UnrelatedEventsReadOnlyPropertiesNeededForInvalidation()
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\old");
        replay.End(2, 1);
        replay.Event(12, 3, 99, new() { ["Irp"] = 2, ["FileObject"] = 11 });
        replay.Event(24, 4, 0, new() { ["Irp"] = 2 });
        Assert.Empty(replay.Report().Gaps);
    }

    [Fact]
    public void WriteAfterUnrelatedReuseCannotUseCompletedOpenPath()
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\old");
        replay.End(2, 1, info: 1);
        replay.Create(3, 99, 2, 11, @"X:\Fiction\unrelated");
        replay.End(4, 2);
        replay.Write(5, 3, 11);
        replay.End(6, 3);
        var report = replay.Report();
        Assert.Contains("Write path unavailable", report.Gaps);
        Assert.DoesNotContain(report.Files, f => f.Operation == "Write");
    }

    [Fact]
    public void NonzeroStatusCannotEstablishObjectPath()
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\failed");
        replay.End(2, 1, status: 1);
        replay.Write(3, 2, 11);
        replay.End(4, 2);
        Assert.DoesNotContain(replay.Report().Files, f => f.Operation == "Write");
    }

    [Fact]
    public void SuccessfulOpenCanEstablishObjectPath()
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\opened");
        replay.End(2, 1, info: 1);
        replay.Write(3, 2, 11);
        replay.End(4, 2);
        Assert.Contains(replay.Report().Files, f => f.Operation == "Write" && f.Path == @"X:\Fiction\opened");
    }

    [Fact]
    public void UnrelatedReuseInvalidatesOnlyItsObjectWithoutInterruptingOtherRequests()
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\old");
        replay.End(2, 1);
        replay.Create(3, 10, 3, 13, @"X:\Fiction\other");
        replay.Create(4, 99, 2, 11, @"X:\Fiction\unrelated");
        replay.End(5, 2);
        replay.End(6, 3);
        replay.Write(7, 4, 13);
        replay.End(8, 4);
        var report = replay.Report();
        Assert.Empty(report.Gaps);
        Assert.Contains(report.Files, f => f.Operation == "Write" && f.Path == @"X:\Fiction\other");
        Assert.DoesNotContain(report.Files, f => f.Path == @"X:\Fiction\unrelated");
    }

    [Theory]
    [InlineData(19, 10, 0)]
    [InlineData(19, 10, 1)]
    [InlineData(19, 10, 2)]
    [InlineData(19, 99, 0)]
    [InlineData(19, 99, 1)]
    [InlineData(19, 99, 2)]
    [InlineData(29, 10, 0)]
    [InlineData(29, 10, 1)]
    [InlineData(29, 10, 2)]
    [InlineData(29, 99, 0)]
    [InlineData(29, 99, 1)]
    [InlineData(29, 99, 2)]
    [InlineData(27, 10, 0)]
    [InlineData(27, 10, 1)]
    [InlineData(27, 10, 2)]
    [InlineData(27, 99, 0)]
    [InlineData(27, 99, 1)]
    [InlineData(27, 99, 2)]
    public void RenameOfScopedObjectDiscardsEvidence(int id, int pid, int stage)
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\old");
        if (stage != 1) replay.End(2, 1);
        if (stage == 2) replay.Write(3, 2, 11);
        replay.Event((ushort)id, 4, (uint)pid, new() { ["Irp"] = 9, ["FileObject"] = 11 });
        if (stage == 1) replay.End(5, 1);
        if (stage == 2) replay.End(5, 2);
        replay.Write(6, 3, 11);
        replay.End(7, 3);
        var report = replay.Report();
        Assert.Contains("File path changed during tracking", report.Gaps);
        Assert.Empty(report.Files);
    }

    [Theory]
    [InlineData(19)]
    [InlineData(29)]
    [InlineData(27)]
    public void RenameOfUnknownObjectDoesNotInterruptScopedRequests(int id)
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\old");
        replay.End(2, 1);
        replay.Write(3, 2, 11);
        replay.Event((ushort)id, 4, 99, new() { ["Irp"] = 9, ["FileObject"] = 99 });
        replay.End(5, 2);
        var report = replay.Report();
        Assert.Empty(report.Gaps);
        Assert.Contains(report.Files, f => f.Operation == "Write" && f.Path == @"X:\Fiction\old");
    }
}
