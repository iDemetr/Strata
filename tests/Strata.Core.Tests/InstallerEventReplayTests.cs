using System.Text;
using System.Text.Json;
using CORE.History;
using CORE.Library;
using CORE.Plugins.Installations;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallerEventReplayTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch.AddDays(20000);
    private static DateTimeOffset T(int seconds) => Start.AddSeconds(seconds);

    // Supply the same headers and named properties read by the native callback,
    // without starting ETW or opening any recorded path.
    private sealed class Replay
    {
        internal readonly InstallerTraceEvidence Evidence = new(new(10, T(0), "fictional setup"), T(1));
        internal readonly InstallerTraceSessionState State;
        internal Replay() => State = new(Evidence, T(2));

        internal void Event(bool process, ushort id, int second, uint pid, uint tid,
            Dictionary<string, ulong> numbers, string path = "")
        {
            var header = new Native.Header
            {
                Provider = process ? Native.ProcessProvider : Native.FileProvider,
                Event = new Native.Descriptor { Id = id, Version = 1 },
                Timestamp = T(second).UtcDateTime.ToFileTimeUtc(),
                ProcessId = pid, ThreadId = tid
            };
            State.Decode(header, name => numbers[name], name =>
                name == "FileName" ? path : throw new InvalidOperationException(name));
        }

        internal void StartChild(int second, uint pid, uint parent) =>
            Event(true, 1, second, pid, 0, new()
            {
                ["ProcessID"] = pid, ["ParentProcessID"] = parent,
                ["CreateTime"] = (ulong)T(second).UtcDateTime.ToFileTimeUtc()
            });

        internal void Stop(int second, uint pid) =>
            Event(true, 2, second, pid, 0, new() { ["ProcessID"] = pid });

        internal void Create(int second, uint pid, ulong irp, ulong obj, string path, bool directory = false) =>
            Event(false, 12, second, pid, 7, new()
            {
                ["Irp"] = irp, ["FileObject"] = obj, ["IssuingThreadId"] = 7,
                ["CreateOptions"] = directory ? 1UL : 0UL
            }, path);

        internal void Write(int second, uint pid, ulong irp, ulong obj) =>
            Event(false, 16, second, pid, 7, new()
            {
                ["Irp"] = irp, ["FileObject"] = obj, ["FileKey"] = obj, ["IssuingThreadId"] = 7
            });

        internal void End(int second, ulong irp, ulong info, ulong status = 0) =>
            Event(false, 24, second, 0, 0, new()
            {
                ["Irp"] = irp, ["ExtraInformation"] = info, ["Status"] = status
            });

        internal InstallerTraceReport Report() => State.Report();
    }

    private sealed class Source : IInstallerLaunchSource
    {
        internal readonly List<InstallerLaunch> Running = new() { new(10, T(0), "fictional setup") };
        public IReadOnlyList<InstallerLaunch> FindCandidates() => Running.ToArray();
        public bool IsRunning(InstallerLaunch launch) => Running.Any(p =>
            p.ProcessId == launch.ProcessId && p.StartedUtc == launch.StartedUtc);
    }

    private sealed class ReplayBackend(Replay replay, Func<DateTimeOffset> clock) : IInstallerTrackingBackend
    {
        internal InstallerTraceReport? Result;
        public IDisposable Start(InstallerLaunch launch, DateTimeOffset consentUtc) => new Lifetime(this, replay, clock);

        private sealed class Lifetime(ReplayBackend owner, Replay replay, Func<DateTimeOffset> clock)
            : IDisposable, IInstallerTrackingLifetime
        {
            public bool CanStop(DateTimeOffset now) => replay.State.CanStop;
            public void Complete() => replay.State.Complete();
            public void Dispose()
            {
                if (replay.State.Stop(clock())) owner.Result = replay.Report();
            }
        }
    }

    [Fact]
    public void ChildContinuesAfterRootExitAndCancellationRejectsPassport()
    {
        using var fixture = new ConfinedFixture();
        var r = new Replay();
        var source = new Source();
        var now = T(1);
        var backend = new ReplayBackend(r, () => now);
        using var consent = new InstallerConsent(source, backend, T(-1), () => now);
        Assert.True(consent.Respond(Assert.Single(consent.Poll()).Id, true, now));
        r.StartChild(3, 20, 10);
        r.Stop(4, 10);
        source.Running.Clear();
        now = T(5);
        consent.Poll();
        now = T(8);
        consent.Poll();
        Assert.Null(backend.Result);
        r.Create(6, 20, 1, 11, @"X:\Fiction\child");
        r.End(7, 1, 2);
        r.Write(8, 20, 2, 11);
        r.End(9, 2, 12);
        now = T(10);
        consent.Dispose();
        var report = Assert.IsType<InstallerTraceReport>(backend.Result);
        Assert.Contains("Tracking ended with outstanding processes", report.Gaps);
        Assert.Equal(new[] { "Create", "Write" }, report.Files.Select(f => f.Operation));
        Assert.Throws<ArgumentException>(() => PassportCommands.Run(
            ["passport", "installer", fixture.FileAt("history.json"), Guid.NewGuid().ToString(), "--confirm"],
            new StringReader(JsonSerializer.Serialize(report))));
    }

    [Fact]
    public void UnrelatedActivityDuringDrainCannotInvalidateFinishedTree()
    {
        var r = new Replay();
        r.StartChild(3, 20, 10);
        r.Stop(4, 10);
        r.Create(5, 20, 1, 11, @"Y:\Fiction\settings");
        r.End(6, 1, 2);
        r.Stop(7, 20);
        Assert.True(r.State.CanStop);
        r.StartChild(8, 20, 99);
        r.Event(false, 19, 9, 20, 7, new() { ["Irp"] = 2, ["FileObject"] = 11 });
        r.Create(10, 20, 3, 12, @"Y:\Fiction\unrelated");
        r.End(11, 3, 2);
        r.State.Complete();
        r.State.Stop(T(12));
        var report = r.Report();
        Assert.Empty(report.Gaps);
        Assert.Equal("Stopped", report.Status);
        Assert.Equal(@"Y:\Fiction\settings", Assert.Single(report.Files).Path);
        Assert.Equal(2, report.Processes!.Count);
    }

    [Fact]
    public void DecoderExcludesEventsAtCutoffWhileTreeIsActive()
    {
        var r = new Replay();
        var decoder = new InstallerEventDecoder(r.Evidence, reason => throw new InvalidOperationException(reason));
        Native.Header Header(int second) => new()
        {
            Provider = Native.ProcessProvider, Event = new Native.Descriptor { Id = 2, Version = 1 },
            Timestamp = T(second).UtcDateTime.ToFileTimeUtc()
        };
        r.StartChild(3, 20, 10);
        decoder.Decode(Header(9), T(2), T(10), _ => 20, _ => "");
        decoder.Decode(Header(10), T(2), T(10), _ => 10, _ => "");
        Assert.False(r.Evidence.IsTracked(20, T(11)));
        Assert.True(r.Evidence.IsTracked(10, T(11)));
    }

    [Fact]
    public void LateEventBeforeFinalExitStillInvalidatesFinishedTree()
    {
        var r = new Replay();
        r.Create(3, 10, 1, 11, @"X:\Fiction\completed");
        r.End(4, 1, 2);
        r.Stop(7, 10);
        r.StartChild(8, 90, 99);
        r.StartChild(6, 20, 10);
        Assert.Contains("Events out of order", r.Report().Gaps);
        Assert.Empty(r.Report().Files);
    }

    [Fact]
    public void StopSkipsUnrelatedPayloadsAndLateLossDiscardsEarlierFiles()
    {
        var r = new Replay();
        r.Create(3, 10, 1, 11, @"X:\Fiction\file");
        r.End(4, 1, 2);
        r.Stop(5, 10);
        r.State.Complete();
        Assert.True(r.State.Stop(T(10)));
        Assert.False(r.State.Stop(T(11)));
        Assert.Single(r.Report().Files);
        int reads = 0;
        Native.Header Header(int second) => new()
        {
            Provider = Native.ProcessProvider, Event = new Native.Descriptor { Id = 1, Version = 1 },
            Timestamp = T(second).UtcDateTime.ToFileTimeUtc()
        };
        ulong Number(string name) { reads++; return name == "ProcessID" ? 30UL : 99UL; }
        r.State.Decode(Header(9), Number, _ => "");
        Assert.Equal(0, reads);
        r.State.Decode(Header(10), Number, _ => "");
        Assert.Equal(0, reads);
        r.State.CheckLoss(1, 0, 0, T(12));
        var report = r.Report();
        Assert.Equal("Partial", report.Status);
        Assert.Contains("ETW events lost", report.Gaps);
        Assert.Empty(report.Files);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<InstallerTraceProcess>>(report.Processes));
        Assert.Throws<ArgumentException>(() => CollectionHistory.AddPassportInstallerEvidence(
            "unused", Guid.NewGuid(), report, confirmed: true));
    }

    [Fact]
    public void LateCompletionAfterExitCannotEnterPassport()
    {
        using var fixture = new ConfinedFixture();
        var r = new Replay();
        r.Create(3, 10, 1, 11, @"X:\Fiction\completed");
        r.End(4, 1, 2);
        r.StartChild(5, 20, 10);
        r.Create(6, 20, 2, 12, @"X:\Fiction\pending");
        r.Stop(7, 99);
        r.Stop(8, 20);
        r.End(9, 2, 2);
        var report = r.Report();
        Assert.Single(report.Files);
        Assert.Contains("Process exited with incomplete file requests", report.Gaps);
        Assert.Throws<ArgumentException>(() => CollectionHistory.AddPassportInstallerEvidence(
            fixture.FileAt("history.json"), Guid.NewGuid(), report, confirmed: true));
    }

    [Theory]
    [InlineData(true, 0L)]
    [InlineData(true, -1L)]
    [InlineData(true, long.MaxValue)]
    [InlineData(false, 0L)]
    [InlineData(false, -1L)]
    [InlineData(false, long.MaxValue)]
    public void InvalidKnownProviderTimestampDiscardsAllEvidence(bool process, long timestamp)
    {
        var r = new Replay();
        r.Create(3, 10, 1, 11, @"X:\Fiction\file");
        r.End(4, 1, 2);
        Assert.Single(r.Report().Files);
        var header = new Native.Header
        {
            Provider = process ? Native.ProcessProvider : Native.FileProvider,
            Event = new Native.Descriptor { Id = process ? (ushort)2 : (ushort)14, Version = 1 },
            Timestamp = timestamp,
            ProcessId = 10
        };
        r.State.Decode(header, _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException());
        Assert.True(r.State.HasFailed);
        r.Write(5, 10, 2, 11);
        r.End(6, 2, 10);
        var report = r.Report();
        Assert.Contains("Trace coverage incomplete", report.Gaps);
        Assert.Empty(report.Files);
        Assert.Empty(report.Processes!);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(long.MaxValue)]
    public void InvalidUnrelatedProviderTimestampDoesNotAffectAttribution(long timestamp)
    {
        var r = new Replay();
        r.Create(3, 10, 1, 11, @"X:\Fiction\file");
        r.End(4, 1, 2);
        var header = new Native.Header
        {
            Provider = Guid.Empty,
            Event = new Native.Descriptor { Id = 14, Version = 1 },
            Timestamp = timestamp
        };
        r.State.Decode(header, _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException());
        Assert.False(r.State.HasFailed);
        r.Write(5, 10, 2, 11);
        r.End(6, 2, 10);
        Assert.Empty(r.Report().Gaps);
        Assert.Equal(new[] { "Create", "Write" }, r.Report().Files.Select(f => f.Operation));
    }

    [Theory]
    [InlineData(0UL, 11UL, @"X:\Fiction\file")]
    [InlineData(1UL, 0UL, @"X:\Fiction\file")]
    [InlineData(1UL, 11UL, " ")]
    public void MalformedTrackedCreateClosesAttribution(ulong irp, ulong obj, string path)
    {
        var r = new Replay();
        r.Create(3, 10, irp, obj, path);
        r.End(4, irp, 2);
        r.Create(5, 10, 2, 12, @"X:\Fiction\later");
        r.End(6, 2, 2);
        Assert.Empty(r.Report().Files);
        Assert.Contains("Malformed file request", r.Report().Gaps);
    }

    [Fact]
    public void DecodedEventsReachConfirmedPassportThroughCliJsonImport()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/One");
        fixture.Write("apps/One/One.exe", Encoding.UTF8.GetBytes("fictional one"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        CatalogStore.Initialize(catalog);
        var app = CatalogStore.Add(catalog, fixture.PathFor("apps/One"), "One.exe");
        CollectionHistory.Update(fixture.PathFor("apps"), history, catalog);

        var r = new Replay();
        var source = new Source();
        var now = T(1);
        var backend = new ReplayBackend(r, () => now);
        using var consent = new InstallerConsent(source, backend, T(-1), () => now);
        Assert.True(consent.Respond(Assert.Single(consent.Poll()).Id, true, now));
        r.StartChild(0, 22, 10); // Before consent.
        r.StartChild(1, 21, 10); // Before trace start, even though after consent.
        r.Create(1, 10, 90, 90, @"X:\Fiction\before");
        r.End(1, 90, 2);
        r.Create(3, 10, 1, 11, @"X:\Fiction\dir", true);
        r.End(4, 1, 2);
        r.StartChild(5, 20, 10);
        r.Create(6, 20, 2, 12, @"Y:\Fiction\file");
        r.End(7, 2, 2);
        r.Write(8, 20, 3, 12);
        r.End(9, 3, 32);
        r.Create(10, 10, 4, 14, @"Z:\Fiction\other");
        r.End(11, 4, 2);
        r.Write(12, 10, 5, 14);
        r.End(13, 5, 4);
        r.StartChild(14, 30, 99);
        r.Create(15, 30, 6, 16, @"X:\Fiction\unrelated");
        r.End(16, 6, 2);
        r.Create(17, 21, 7, 17, @"X:\Fiction\early-child");
        r.End(18, 7, 2);
        r.Create(19, 22, 8, 18, @"X:\Fiction\pre-consent-child");
        r.End(20, 8, 2);
        Assert.Equal("Running", r.Report().Status);
        Assert.Throws<ArgumentException>(() => CollectionHistory.AddPassportInstallerEvidence(
            history, app.Id, r.Report(), confirmed: true));
        r.Stop(21, 20);
        r.Stop(22, 10);
        source.Running.Clear();
        now = T(23);
        consent.Poll();
        Assert.Null(backend.Result);
        now = T(26);
        consent.Poll();
        var report = Assert.IsType<InstallerTraceReport>(backend.Result);
        Assert.Equal("Stopped", report.Status);
        Assert.Empty(report.Gaps);
        Assert.Equal(new[] { "DirectoryCreated", "Create", "Write", "Create", "Write" },
            report.Files.Select(f => f.Operation));
        Assert.Equal(new[] { 10, 20, 20, 10, 10 }, report.Files.Select(f => f.ProcessId));
        var processes = Assert.IsAssignableFrom<IReadOnlyList<InstallerTraceProcess>>(report.Processes);
        Assert.Equal(new InstallerTraceProcess[]
        {
            new(10, null, T(0), T(22)),
            new(20, 10, T(5), T(21))
        }, processes);
        using var input = new StringReader(JsonSerializer.Serialize(report));
        Assert.True(PassportCommands.Run(["passport", "installer", history, app.Id.ToString(), "--confirm"], input));
        var saved = Assert.Single(CollectionHistory.ShowPassport(history, app.Id).InstallerEvidence);
        Assert.Equal(app.Sha256, saved.CatalogSha256);
        Assert.Equal(report.Files.ToArray(), saved.Report.Files.ToArray());
        Assert.Equal(processes.ToArray(), saved.Report.Processes!.ToArray());
    }

    [Fact]
    public void SupersedeAndOverwriteCompletionsReachConfirmedPassport()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/One");
        fixture.Write("apps/One/One.exe", Encoding.UTF8.GetBytes("fictional one"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        CatalogStore.Initialize(catalog);
        var app = CatalogStore.Add(catalog, fixture.PathFor("apps/One"), "One.exe");
        CollectionHistory.Update(fixture.PathFor("apps"), history, catalog);

        var r = new Replay();
        r.Create(3, 10, 1, 11, @"X:\Fiction\superseded");
        r.End(4, 1, 0); // FILE_SUPERSEDED
        r.StartChild(5, 20, 10);
        r.Create(6, 20, 2, 12, @"X:\Fiction\overwritten");
        r.End(7, 2, 3); // FILE_OVERWRITTEN
        r.StartChild(8, 30, 99);
        r.Create(9, 30, 3, 13, @"X:\Fiction\unrelated");
        r.End(10, 3, 3);
        r.Stop(11, 20);
        r.Stop(12, 10);
        r.State.Complete();
        Assert.True(r.State.Stop(T(13)));
        var report = r.Report();
        Assert.Equal("Stopped", report.Status);
        Assert.Empty(report.Gaps);
        Assert.Equal(new[] { "Supersede", "Overwrite" }, report.Files.Select(f => f.Operation));
        Assert.Equal(new[] { 10, 20 }, report.Files.Select(f => f.ProcessId));
        Assert.True(PassportCommands.Run(["passport", "installer", history, app.Id.ToString(), "--confirm"],
            new StringReader(JsonSerializer.Serialize(report))));
        var saved = Assert.Single(CollectionHistory.ShowPassport(history, app.Id).InstallerEvidence);
        Assert.Equal(app.Sha256, saved.CatalogSha256);
        Assert.Equal(report.Files.ToArray(), saved.Report.Files.ToArray());
    }

    [Fact]
    public void ReusedProcessIdCannotExtendOrWriteToTheTree()
    {
        var r = new Replay();
        r.StartChild(3, 20, 10);
        r.Stop(4, 20);
        r.StartChild(5, 20, 10);
        r.Create(6, 20, 1, 11, @"X:\Fiction\reused");
        r.End(7, 1, 2);
        var report = r.Report();
        Assert.Empty(report.Files);
        Assert.Contains("Process ID reused", report.Gaps);
        Assert.Equal(new InstallerTraceProcess[]
        {
            new(10, null, T(0), null),
            new(20, 10, T(3), T(4))
        }, report.Processes!);
    }

    [Fact]
    public void IncompleteMalformedAndFailedEventsCannotBeImported()
    {
        using var fixture = new ConfinedFixture();
        var history = fixture.FileAt("history.json");
        var r = new Replay();
        r.Create(3, 10, 1, 11, @"X:\Fiction\opened");
        r.End(4, 1, 1); // Opened, not created.
        r.Write(5, 10, 2, 11);
        r.End(6, 2, 0);
        r.Create(7, 10, 3, 13, @"X:\Fiction\denied");
        r.End(8, 3, 2, 0xC0000022);
        r.Create(9, 10, 4, 14, @"X:\Fiction\unfinished");
        var incomplete = r.Report();
        Assert.Empty(incomplete.Files);
        Assert.Contains("Incomplete file requests", incomplete.Gaps);
        var command = new[] { "passport", "installer", history, Guid.NewGuid().ToString(), "--confirm" };
        Assert.Throws<ArgumentException>(() => PassportCommands.Run(command, new StringReader(JsonSerializer.Serialize(incomplete))));
        Assert.Throws<JsonException>(() => PassportCommands.Run(command, new StringReader("{")));
        r.Event(false, 12, 10, 10, 7, new() { ["Irp"] = 5, ["FileObject"] = 15,
            ["IssuingThreadId"] = 8, ["CreateOptions"] = 0 }, @"X:\Fiction\wrong-thread");
        Assert.Contains("Issuing thread cannot be confirmed", r.Report().Gaps);
        Assert.Throws<ArgumentException>(() => PassportCommands.Run(command,
            new StringReader(JsonSerializer.Serialize(r.Report()))));
    }
}
