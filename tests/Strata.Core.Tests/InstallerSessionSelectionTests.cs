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
    {
        string[] args = session is Guid id
            ? ["passport", "installer", history, passport.ToString(), "--session", id.ToString(), "--confirm"]
            : ["passport", "installer", history, passport.ToString(), "--confirm"];
        return PassportCommands.Run(args, new StringReader(input));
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
}
