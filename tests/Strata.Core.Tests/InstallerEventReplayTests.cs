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
        internal readonly InstallerEventDecoder Decoder;
        internal Replay() => Decoder = new(Evidence, reason => Evidence.Gap(reason, T(100)));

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
            Decoder.Decode(header, T(2), null, name => numbers[name], name =>
                name == "FileName" ? path : throw new InvalidOperationException(name));
        }

        internal void StartChild(int second, uint pid, uint parent) =>
            Event(true, 1, second, pid, 0, new() { ["ProcessID"] = pid, ["ParentProcessID"] = parent });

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
                ["Irp"] = irp, ["FileObject"] = obj, ["IssuingThreadId"] = 7
            });

        internal void End(int second, ulong irp, ulong info, ulong status = 0) =>
            Event(false, 24, second, 0, 0, new()
            {
                ["Irp"] = irp, ["ExtraInformation"] = info, ["Status"] = status
            });

        internal InstallerTraceReport Report() => Evidence.Snapshot("Stopped") with { TraceStartedUtc = T(2) };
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
        var report = r.Report();
        Assert.Empty(report.Gaps);
        Assert.Equal(new[] { "DirectoryCreated", "Create", "Write", "Create", "Write" },
            report.Files.Select(f => f.Operation));
        Assert.Equal(new[] { 10, 20, 20, 10, 10 }, report.Files.Select(f => f.ProcessId));
        using var input = new StringReader(JsonSerializer.Serialize(report));
        Assert.True(PassportCommands.Run(["passport", "installer", history, app.Id.ToString(), "--confirm"], input));
        var saved = Assert.Single(CollectionHistory.ShowPassport(history, app.Id).InstallerEvidence);
        Assert.Equal(app.Sha256, saved.CatalogSha256);
        Assert.Equal(report.Files.ToArray(), saved.Report.Files.ToArray());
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
