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

        internal void Event(ushort id, int second, uint pid, Dictionary<string, ulong> values, string path = "", uint threadId = 7)
        {
            var header = new Native.Header
            {
                Provider = Native.FileProvider,
                Event = new Native.Descriptor { Id = id, Version = 1 },
                Timestamp = Start.AddSeconds(second).UtcDateTime.ToFileTimeUtc(),
                ProcessId = pid, ThreadId = threadId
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

        internal void Write(int second, ulong irp, ulong obj, ulong? key = null) =>
            Event(16, second, 10, new() { ["Irp"] = irp, ["FileObject"] = obj, ["FileKey"] = key ?? obj, ["IssuingThreadId"] = 7 });

        internal void Rename(ushort id, int second, ulong obj, ulong key) =>
            Event(id, second, 99, new() { ["Irp"] = 9, ["FileObject"] = obj, ["FileKey"] = key });

        internal InstallerTraceReport Report() => state.Report();
    }

    [Theory]
    [InlineData(0U, 12)]
    [InlineData(uint.MaxValue, 12)]
    [InlineData(0U, 16)]
    [InlineData(uint.MaxValue, 16)]
    public void InvalidMatchingThreadIdsCannotConfirmIssuer(uint threadId, int eventId)
    {
        var replay = new Replay();
        if (eventId == 16)
        {
            replay.Create(1, 10, 1, 11, @"X:\Fiction\opened");
            replay.End(2, 1, info: 1);
        }

        var values = new Dictionary<string, ulong>
        {
            ["Irp"] = 2, ["FileObject"] = 11, ["FileKey"] = 11,
            ["IssuingThreadId"] = threadId, ["CreateOptions"] = 0
        };
        replay.Event((ushort)eventId, 3, 10, values, @"X:\Fiction\opened", threadId);
        replay.End(4, 2);
        var report = replay.Report();
        Assert.Contains("Issuing thread cannot be confirmed", report.Gaps);
        Assert.Empty(report.Files);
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

    [Theory]
    [InlineData(1u)]
    [InlineData(0xC0000034u)]
    [InlineData(0xC000003Au)]
    public void NonzeroStatusCannotEstablishObjectPath(uint status)
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\failed");
        replay.End(2, 1, status: status, info: 0);
        replay.Write(3, 2, 11);
        replay.End(4, 2);
        Assert.Empty(replay.Report().Files);
        Assert.Contains("Write path unavailable", replay.Report().Gaps);
    }

    [Theory]
    [InlineData(4UL)]
    [InlineData(5UL)]
    [InlineData(6UL)]
    public void ExistenceResultsAndUnknownValuesCannotEstablishAWritePath(ulong result)
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\probe");
        replay.End(2, 1, info: result);
        replay.Write(3, 2, 11);
        replay.End(4, 2);
        Assert.Empty(replay.Report().Files);
        Assert.Contains("Write path unavailable", replay.Report().Gaps);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NonzeroCompletionStatusCannotBecomeSuccessThroughTruncation(bool create)
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\opened");
        if (!create)
        {
            replay.End(2, 1, info: 1);
            replay.Write(3, 2, 11);
        }
        replay.End(4, create ? 1UL : 2UL, status: 1UL << 32);
        Assert.Empty(replay.Report().Files);
        Assert.NotEmpty(replay.Report().Gaps);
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
        replay.Event((ushort)id, 4, (uint)pid, new() { ["Irp"] = 9, ["FileObject"] = 11, ["FileKey"] = 11 });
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
        replay.Event((ushort)id, 4, 99, new() { ["Irp"] = 9, ["FileObject"] = 99, ["FileKey"] = 99 });
        replay.End(5, 2);
        var report = replay.Report();
        Assert.Empty(report.Gaps);
        Assert.Contains(report.Files, f => f.Operation == "Write" && f.Path == @"X:\Fiction\old");
    }

    [Theory]
    [InlineData(19, 0, false)]
    [InlineData(19, 1, false)]
    [InlineData(19, 2, false)]
    [InlineData(19, 3, false)]
    [InlineData(27, 0, true)]
    [InlineData(27, 1, true)]
    [InlineData(27, 2, true)]
    [InlineData(27, 3, true)]
    [InlineData(29, 0, true)]
    [InlineData(29, 1, true)]
    [InlineData(29, 2, true)]
    [InlineData(29, 3, true)]
    public void RenameThroughAnotherObjectInvalidatesScopedPath(int id, int stage, bool equalTime)
    {
        var replay = new Replay();
        int At(int second) => equalTime ? 1 : second;
        replay.Create(At(1), 10, 1, 11, @"X:\Fiction\old");
        if (stage != 1) replay.End(At(2), 1, info: 1);
        if (stage >= 2) replay.Write(At(3), 2, 11, 42);
        if (stage == 3) replay.Close(At(4), 11);
        replay.Rename((ushort)id, At(5), 99, 42);
        if (stage == 1) replay.End(At(6), 1, info: 1);
        if (stage >= 2) replay.End(At(6), 2);
        else
        {
            replay.Write(At(7), 3, 11, 42);
            replay.End(At(8), 3);
        }
        Assert.Contains("File path changed during tracking", replay.Report().Gaps);
        Assert.DoesNotContain(replay.Report().Files, f => f.Operation == "Write");
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(43UL)]
    public void RenameWithUnrelatedOrZeroKeyDoesNotInvalidateScopedWrite(ulong renameKey)
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\old");
        replay.End(2, 1, info: 1);
        replay.Rename(19, 3, 99, renameKey);
        replay.Write(4, 2, 11, 42);
        replay.End(5, 2);
        Assert.Empty(replay.Report().Gaps);
        Assert.Contains(replay.Report().Files, f => f.Operation == "Write" && f.Path == @"X:\Fiction\old");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingWriteKeyDoesNotHideRenameOfKnownFile(bool renameWhileWriting)
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\old");
        replay.End(2, 1, info: 1);
        replay.Write(3, 2, 11, 42);
        replay.End(4, 2);
        if (!renameWhileWriting) replay.Rename(19, 5, 99, 42);
        replay.Write(6, 3, 11, 0);
        if (renameWhileWriting) replay.Rename(19, 7, 99, 42);
        replay.End(8, 3);
        Assert.Contains("File path changed during tracking", replay.Report().Gaps);
        Assert.Empty(replay.Report().Files);
    }

    [Fact]
    public void PendingWriteSharesKeyLearnedBeforeCloseButNotFromReusedObject()
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\old");
        replay.End(2, 1, info: 1);
        replay.Write(3, 2, 11, 0);
        replay.Write(4, 3, 11, 42);
        replay.End(5, 3);
        replay.Close(6, 11);
        replay.Create(7, 10, 4, 11, @"X:\Fiction\new");
        replay.End(8, 4, info: 1);
        replay.Write(9, 5, 11, 43);
        replay.End(10, 5);
        Assert.Equal("Incomplete file requests", Assert.Single(replay.Report().Gaps));
        replay.Rename(19, 11, 99, 42);
        replay.End(12, 2);
        Assert.Contains("File path changed during tracking", replay.Report().Gaps);
        Assert.Empty(replay.Report().Files);
    }

    [Fact]
    public void ConflictingKeysOnOneOpenPreventAttribution()
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\file");
        replay.End(2, 1, info: 1);
        replay.Write(3, 2, 11, 42);
        replay.End(4, 2);
        replay.Write(5, 3, 11, 43);
        replay.End(6, 3);
        Assert.Contains("File identity changed during tracking", replay.Report().Gaps);
        Assert.Empty(replay.Report().Files);
    }

    [Fact]
    public void FreshOpenAfterRenameCanUseSameKey()
    {
        var replay = new Replay();
        replay.Create(1, 10, 1, 11, @"X:\Fiction\old");
        replay.End(2, 1, info: 1);
        replay.Rename(27, 3, 99, 42);
        replay.Create(4, 10, 2, 12, @"X:\Fiction\new");
        replay.End(5, 2, info: 1);
        replay.Write(6, 3, 12, 42);
        replay.End(7, 3);
        Assert.Empty(replay.Report().Gaps);
        Assert.Contains(replay.Report().Files, f => f.Operation == "Write" && f.Path == @"X:\Fiction\new");
    }
}
