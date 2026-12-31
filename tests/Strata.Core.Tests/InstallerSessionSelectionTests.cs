using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CORE.History;
using CORE.Library;
using CORE.Plugins.Installations;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallerSessionSelectionTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;

    private static InstallerTraceReport Report(int pid)
    {
        var trace = new InstallerTraceEvidence(new(pid, Start, "fictional setup"), Start.AddSeconds(1));
        trace.FileBegin(1, pid, Start.AddSeconds(2), @"D:\Fictional\data", true);
        trace.FileEnd(1, Start.AddSeconds(3), 0, 2);
        trace.ProcessStop(pid, Start.AddSeconds(4));
        return trace.Snapshot("Stopped");
    }

    private static (string History, Guid Passport) CreatePassport(ConfinedFixture fixture)
    {
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/One");
        fixture.Write("apps/One/One.exe", Encoding.UTF8.GetBytes("fictional one"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        CatalogStore.Initialize(catalog);
        var app = CatalogStore.Add(catalog, fixture.PathFor("apps/One"), "One.exe");
        CollectionHistory.Update(fixture.PathFor("apps"), history, catalog);
        return (history, app.Id);
    }

    private static string Lines(params InstallerTraceReport[] reports) =>
        string.Join("\n", reports.Select(report => JsonSerializer.Serialize(report)));

    private static bool Import(string history, Guid passport, string input, Guid? session = null)
        => Import(history, passport, new StringReader(input), session);

    private static bool Import(string history, Guid passport, TextReader input, Guid? session = null)
    {
        string[] args = session is Guid id
            ? ["passport", "installer", history, passport.ToString(), "--session", id.ToString(), "--confirm"]
            : ["passport", "installer", history, passport.ToString(), "--confirm"];
        return PassportCommands.Run(args, input);
    }

    private sealed class PaddingReader(int padding, string tail) : TextReader
    {
        private int remaining = padding;
        private readonly StringReader suffix = new(tail);

        public override int Read(char[] buffer, int index, int count)
        {
            if (remaining == 0) return suffix.Read(buffer, index, count);
            var size = Math.Min(remaining, count);
            Array.Fill(buffer, ' ', index, size);
            remaining -= size;
            return size;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) suffix.Dispose();
            base.Dispose(disposing);
        }
    }

    private sealed class CharacterReader(string value) : StringReader(value)
    {
        public override int Read(char[] buffer, int index, int count) =>
            base.Read(buffer, index, Math.Min(count, 1));
    }

    [Fact]
    public void SessionIdIsStableAcrossSnapshotsAndDistinctAcrossEvidenceInstances()
    {
        var launch = new InstallerLaunch(123, Start, "fictional setup");
        var trace = new InstallerTraceEvidence(launch, Start.AddSeconds(1));
        var first = trace.Snapshot("Running").SessionId;
        Assert.NotNull(first);
        Assert.NotEqual(Guid.Empty, first.Value);
        Assert.Equal(first, trace.Snapshot("Stopped").SessionId);
        Assert.NotEqual(first, new InstallerTraceEvidence(launch, Start.AddSeconds(1)).Snapshot("Running").SessionId);
    }

    [Fact]
    public void SelectsOneCompleteReportAmongUnrelatedPartialReports()
    {
        using var fixture = new ConfinedFixture();
        var (history, passport) = CreatePassport(fixture);
        var chosen = Report(123);
        var other = Report(456) with
        {
            Status = "Partial",
            Gaps = [new string('x', 9000)]
        };
        var input = "\r\n" + JsonSerializer.Serialize(other) + "\r\n\r\n" +
            JsonSerializer.Serialize(chosen) + "\r\n";
        Assert.True(Import(history, passport, input, chosen.SessionId));
        var saved = Assert.Single(CollectionHistory.ShowPassport(history, passport).InstallerEvidence).Report;
        Assert.Equal(chosen.SessionId, saved.SessionId);
        Assert.Equal(chosen.Launch, saved.Launch);
    }

    [Fact]
    public void SingleLegacyReportWithoutSessionIdRemainsImportable()
    {
        using var fixture = new ConfinedFixture();
        var (history, passport) = CreatePassport(fixture);
        var json = JsonNode.Parse(Lines(Report(123)))!;
        Assert.True(json.AsObject().Remove("SessionId"));
        Assert.True(Import(history, passport, json.ToJsonString()));
        Assert.Null(Assert.Single(CollectionHistory.ShowPassport(history, passport).InstallerEvidence).Report.SessionId);
    }

    [Fact]
    public void LargeWatchOutputRoundTripsThroughSessionImportAndHistory()
    {
        using var fixture = new ConfinedFixture();
        var (history, passport) = CreatePassport(fixture);
        var trace = new InstallerTraceEvidence(new(123, Start, "fictional setup"), Start.AddSeconds(1));
        const int operations = 8000;
        var folder = @"D:\Fictional\" + new string('Ж', 180) + "\\" + new string('Я', 180);
        for (var i = 0; i < operations; i++)
        {
            var time = Start.AddSeconds(2).AddTicks(2 * i);
            trace.FileBegin(1, 123, time, Path.Combine(folder, $"{i}.dat"), true);
            trace.FileEnd(1, time.AddTicks(1), 0, 2);
        }
        trace.ProcessStop(123, Start.AddSeconds(4));
        var report = trace.Snapshot("Stopped");
        Assert.Empty(report.Gaps);
        Assert.Equal(operations, report.Files.Count);
        using (var output = new FileStream(fixture.FileAt("reports.jsonl"), FileMode.CreateNew, FileAccess.Write))
        {
            InstallerCommands.WriteReport(output, report);
            Assert.InRange(output.Length, 16 * 1024 * 1024 + 1, InstallerTraceReport.MaxJsonCharacters);
            InstallerCommands.WriteReport(output, Report(456));
        }
        using var input = File.OpenText(fixture.PathFor("reports.jsonl"));
        Assert.True(Import(history, passport, input, report.SessionId));
        var saved = Assert.Single(CollectionHistory.ShowPassport(history, passport).InstallerEvidence);
        Assert.Equal(report.Files.ToArray(), saved.Report.Files.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReportsAbovePreviousLimitRemainImportable(bool selectSession)
    {
        using var fixture = new ConfinedFixture();
        var (history, passport) = CreatePassport(fixture);
        var report = Report(123);
        var json = JsonSerializer.Serialize(report);
        using var input = new PaddingReader(InstallerTraceReport.MaxJsonCharacters - json.Length,
            selectSession ? json + "\r\n" : json);
        Assert.True(Import(history, passport, input, selectSession ? report.SessionId : null));
        Assert.Equal(report.SessionId, Assert.Single(CollectionHistory.ShowPassport(history, passport).InstallerEvidence).Report.SessionId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OversizedReportsLeaveHistoryUnchanged(bool selectSession)
    {
        using var fixture = new ConfinedFixture();
        var (history, passport) = CreatePassport(fixture);
        var report = Report(123);
        var before = File.ReadAllText(history);
        using var input = new PaddingReader(InstallerTraceReport.MaxJsonCharacters + 1, JsonSerializer.Serialize(report));
        Assert.Throws<ArgumentException>(() => Import(history, passport, input, selectSession ? report.SessionId : null));
        Assert.Equal(before, File.ReadAllText(history));
    }

    [Fact]
    public void JsonLinesAcceptsSurrogatePairSplitAcrossReads()
    {
        using var fixture = new ConfinedFixture();
        var (history, passport) = CreatePassport(fixture);
        var report = Report(123);
        var json = JsonSerializer.Serialize(report).Replace(@"D:\\Fictional\\data", @"D:\\Fictional\\data🚀");
        Assert.Contains("🚀", json);
        using var input = new CharacterReader(json + "\n");
        Assert.True(Import(history, passport, input, report.SessionId));
        Assert.EndsWith("🚀", Assert.Single(CollectionHistory.ShowPassport(history, passport).InstallerEvidence).Report.Files[0].Path);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DuplicateAndUnknownFieldsLeaveHistoryUnchanged(bool selectSession, bool duplicate)
    {
        using var fixture = new ConfinedFixture();
        var (history, passport) = CreatePassport(fixture);
        var report = Report(123);
        var json = JsonSerializer.Serialize(report);
        json = (duplicate ? "{\"Status\":\"Stopped\"," : "{\"Unknown\":true,") + json[1..];
        var before = File.ReadAllText(history);
        Assert.Throws<JsonException>(() => Import(history, passport, json, selectSession ? report.SessionId : null));
        Assert.Equal(before, File.ReadAllText(history));
    }

    [Fact]
    public void InvalidSelectionsLeaveHistoryUnchanged()
    {
        using var fixture = new ConfinedFixture();
        var (history, passport) = CreatePassport(fixture);
        var chosen = Report(123);
        var other = Report(456);
        var before = File.ReadAllText(history);

        void Reject<T>(string input, Guid? session) where T : Exception
        {
            Assert.ThrowsAny<T>(() => Import(history, passport, input, session));
            Assert.Equal(before, File.ReadAllText(history));
        }

        Reject<JsonException>(Lines(chosen, other), null);
        Reject<ArgumentException>(Lines(chosen), Guid.NewGuid());
        Reject<ArgumentException>(Lines(chosen, chosen), chosen.SessionId);
        Reject<ArgumentException>(Lines(chosen, other, other), chosen.SessionId);
        Reject<JsonException>(Lines(chosen) + "\n{broken", chosen.SessionId);
        Reject<ArgumentException>(Lines(chosen with { SessionId = Guid.Empty }), Guid.Empty);
        Reject<ArgumentException>(Lines(chosen, other with { SessionId = null }), chosen.SessionId);
        Reject<ArgumentException>(Lines(chosen with { Status = "Partial", Gaps = ["Access denied"] }, other), chosen.SessionId);
        Reject<ArgumentException>(Lines(chosen, other with { SessionId = chosen.SessionId }), chosen.SessionId);
    }

    [Fact]
    public void TooManySessionsAfterMatchLeaveHistoryUnchanged()
    {
        using var fixture = new ConfinedFixture();
        var (history, passport) = CreatePassport(fixture);
        var chosen = Report(123);
        var before = File.ReadAllText(history);
        var input = new StringBuilder(JsonSerializer.Serialize(chosen));
        for (var i = 1; i <= 4096; i++)
        {
            var id = new Guid(i, 0, 0, new byte[8]);
            input.Append("\n{\"SessionId\":\"").Append(id).Append("\"}");
        }
        Assert.Throws<ArgumentException>(() => Import(history, passport, input.ToString(), chosen.SessionId));
        Assert.Equal(before, File.ReadAllText(history));
    }

    [Fact]
    public void SavedSessionCannotBeReusedWithDifferentLaunchIdentity()
    {
        using var fixture = new ConfinedFixture();
        var (history, passport) = CreatePassport(fixture);
        var chosen = Report(123);
        Assert.True(Import(history, passport, Lines(chosen), chosen.SessionId));
        var before = File.ReadAllText(history);
        var changed = chosen with
        {
            Launch = chosen.Launch with { ProcessId = 456 },
            Processes = [chosen.Processes![0] with { ProcessId = 456 }],
            Files = [chosen.Files[0] with { ProcessId = 456 }]
        };
        Assert.Throws<InvalidOperationException>(() => Import(history, passport, Lines(changed), chosen.SessionId));
        Assert.Equal(before, File.ReadAllText(history));

        changed = chosen with
        {
            Launch = chosen.Launch with { StartedUtc = Start.AddTicks(-1) },
            Processes = [chosen.Processes![0] with { StartedUtc = Start.AddTicks(-1) }]
        };
        Assert.Throws<InvalidOperationException>(() => Import(history, passport, Lines(changed), chosen.SessionId));
        Assert.Equal(before, File.ReadAllText(history));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ModernReportWithoutProcessesIsRejected(bool selectSession, bool afterStop)
    {
        using var fixture = new ConfinedFixture();
        var (history, passport) = CreatePassport(fixture);
        var report = Report(123);
        if (afterStop)
            report = report with { Files = [report.Files[0] with { Time = Start.AddSeconds(5) }] };
        var json = JsonNode.Parse(Lines(report))!;
        Assert.True(json.AsObject().Remove("Processes"));
        var before = File.ReadAllText(history);
        Assert.Throws<ArgumentException>(() => Import(history, passport, json.ToJsonString(),
            selectSession ? report.SessionId : null));
        Assert.Equal(before, File.ReadAllText(history));
    }

    [Fact]
    public void ReusedProcessIdWithNewStartCanBeImported()
    {
        using var fixture = new ConfinedFixture();
        var (history, passport) = CreatePassport(fixture);
        var first = Report(123);
        Assert.True(Import(history, passport, Lines(first), first.SessionId));
        var second = first with
        {
            SessionId = Guid.NewGuid(),
            Launch = first.Launch with { StartedUtc = Start.AddSeconds(10) },
            ConsentUtc = first.ConsentUtc.AddSeconds(10),
            TraceStartedUtc = first.TraceStartedUtc!.Value.AddSeconds(10),
            Processes = [first.Processes![0] with
            {
                StartedUtc = Start.AddSeconds(10),
                StoppedUtc = first.Processes[0].StoppedUtc!.Value.AddSeconds(10)
            }],
            Files = [first.Files[0] with { Time = first.Files[0].Time.AddSeconds(10) }]
        };
        Assert.True(Import(history, passport, Lines(second), second.SessionId));
        Assert.Equal(2, CollectionHistory.ShowPassport(history, passport).InstallerEvidence.Length);
    }
}
