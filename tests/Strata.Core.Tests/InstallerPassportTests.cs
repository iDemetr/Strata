using System.Text;
using System.Text.Json.Nodes;
using CORE.History;
using CORE.Library;
using CORE.Plugins.Installations;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallerPassportTests
{
    [Fact]
    public void ExplicitLinkIsBoundToOneSavedCatalogIdentityAndDeletedWithPassport()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/One");
        fixture.DirectoryAt("apps/Two");
        fixture.Write("apps/One/One.exe", Encoding.UTF8.GetBytes("fictional one"));
        fixture.Write("apps/Two/Two.exe", Encoding.UTF8.GetBytes("fictional two"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        CatalogStore.Initialize(catalog);
        var first = CatalogStore.Add(catalog, fixture.PathFor("apps/One"), "One.exe");
        var second = CatalogStore.Add(catalog, fixture.PathFor("apps/Two"), "Two.exe");
        CollectionHistory.Update(fixture.PathFor("apps"), history, catalog);
        var start = DateTimeOffset.UtcNow.AddMinutes(-2);
        var trace = new InstallerTraceEvidence(new(123, start, "fictional setup"), start.AddSeconds(1));
        trace.FileBegin(1, 123, start.AddSeconds(2), @"D:\Fictional\data", true);
        trace.FileEnd(1, start.AddSeconds(3), 0, 2);
        trace.ProcessStop(123, start.AddSeconds(4));
        var report = trace.Snapshot("Stopped");
        Assert.Throws<ArgumentException>(() =>
            CollectionHistory.AddPassportInstallerEvidence(history, first.Id, report, false));
        Assert.Throws<ArgumentException>(() =>
            CollectionHistory.AddPassportInstallerEvidence(history, first.Id, report with { Status = "Partial" }, true));
        Assert.Throws<ArgumentException>(() =>
            CollectionHistory.AddPassportInstallerEvidence(history, first.Id, report with { Gaps = ["Access denied"] }, true));
        Assert.Throws<ArgumentException>(() =>
            CollectionHistory.AddPassportInstallerEvidence(history, first.Id, report with { TraceStartedUtc = null }, true));
        Assert.Throws<ArgumentException>(() =>
            CollectionHistory.AddPassportInstallerEvidence(history, first.Id,
                report with { TraceStartedUtc = report.ConsentUtc.AddTicks(-1) }, true));
        Assert.Throws<ArgumentException>(() =>
            CollectionHistory.AddPassportInstallerEvidence(history, first.Id,
                report with { TraceStartedUtc = start.AddSeconds(4) }, true));
        CollectionHistory.AddPassportInstallerEvidence(history, first.Id, report, true);
        var evidence = Assert.Single(CollectionHistory.ShowPassport(history, first.Id).InstallerEvidence);
        Assert.Equal(first.Sha256, evidence.CatalogSha256);
        Assert.Equal(report.Launch, evidence.Report.Launch);
        Assert.Empty(CollectionHistory.ShowPassport(history, second.Id).InstallerEvidence);
        Assert.Throws<InvalidOperationException>(() =>
            CollectionHistory.AddPassportInstallerEvidence(history, first.Id, report, true));
        CollectionHistory.DeletePassport(history, first.Id, true);
        CollectionHistory.Update(fixture.PathFor("apps"), history, catalog);
        Assert.DoesNotContain(CollectionHistory.ListPassports(history), p => p.Id == first.Id);
    }

    [Fact]
    public void ProcessTreeMustSupportEveryFileAndItsTiming()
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
        var start = DateTimeOffset.UtcNow.AddMinutes(-2);
        DateTimeOffset T(int seconds) => start.AddSeconds(seconds);
        var root = new InstallerTraceProcess(123, null, T(0), T(4));
        var child = new InstallerTraceProcess(456, 123, T(3), T(9));
        var report = new InstallerTraceReport("Stopped",
            [new(@"D:\Fictional\data", 456, T(5), "Create")], [],
            new(123, T(0), "fictional setup"), T(1), T(2), [root, child]);

        void Reject(InstallerTraceReport invalid)
        {
            var error = Assert.Throws<ArgumentException>(() =>
                CollectionHistory.AddPassportInstallerEvidence(history, app.Id, invalid, true));
            Assert.Contains("valid stopped installer report", error.Message);
        }

        Reject(report with { Files = [report.Files[0] with { ProcessId = 789 }] });
        Reject(report with { Processes = null });
        Reject(report with { Processes = [root, child with { ParentProcessId = 789 }] });
        Reject(report with { Processes = [root, child with { ProcessId = 123 }] });
        Reject(report with { Processes = [root, child with { StartedUtc = T(1) }] });
        Reject(report with { Processes = [root with { StoppedUtc = T(2) }, child] });
        Reject(report with { Processes = [root, child with { StoppedUtc = T(4) }] });
        Reject(report with { Processes = [root, child with { StoppedUtc = null }] });
        Reject(report with { Processes = [root, child with { StoppedUtc = T(2) }] });
        CollectionHistory.AddPassportInstallerEvidence(history, app.Id, report, true);
        Assert.Equal(report.Processes!.ToArray(),
            Assert.Single(CollectionHistory.ShowPassport(history, app.Id).InstallerEvidence).Report.Processes!.ToArray());
        var legacy = JsonNode.Parse(File.ReadAllText(history))!;
        var passport = legacy["Passports"]!.AsArray().Single(p => p!["Id"]!.GetValue<Guid>() == app.Id)!;
        var evidence = passport["InstallerEvidence"]!.AsArray().Single()!;
        Assert.True(evidence["Report"]!.AsObject().Remove("Processes"));
        Assert.True(evidence.AsObject().Remove("AfterSnapshotCount"));
        var legacyHistory = fixture.FileAt("legacy.json");
        fixture.Write("legacy.json", Encoding.UTF8.GetBytes(legacy.ToJsonString()));
        var saved = Assert.Single(CollectionHistory.ShowPassport(legacyHistory, app.Id).InstallerEvidence).Report;
        Assert.Null(saved.Processes);
        Assert.Equal(report.Files.ToArray(), saved.Files.ToArray());
    }

    [Fact]
    public void RootOnlyReportWithoutProcessTreeRemainsImportable()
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
        var start = DateTimeOffset.UtcNow.AddMinutes(-2);
        var report = new InstallerTraceReport("Stopped",
            [new(@"D:\Fictional\data", 123, start.AddSeconds(2), "Create")], [],
            new(123, start, "fictional setup"), start.AddSeconds(1), start.AddSeconds(1));
        CollectionHistory.AddPassportInstallerEvidence(history, app.Id, report, true);
        Assert.Null(Assert.Single(CollectionHistory.ShowPassport(history, app.Id).InstallerEvidence).Report.Processes);
    }

    [Fact]
    public void SameLaunchCannotBeAssociatedWithAnotherPassportUsingNewSessionAndConsent()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/One");
        fixture.DirectoryAt("apps/Two");
        fixture.Write("apps/One/One.exe", Encoding.UTF8.GetBytes("fictional one"));
        fixture.Write("apps/Two/Two.exe", Encoding.UTF8.GetBytes("fictional two"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        CatalogStore.Initialize(catalog);
        var first = CatalogStore.Add(catalog, fixture.PathFor("apps/One"), "One.exe");
        var second = CatalogStore.Add(catalog, fixture.PathFor("apps/Two"), "Two.exe");
        CollectionHistory.Update(fixture.PathFor("apps"), history, catalog);
        var start = DateTimeOffset.UtcNow.AddMinutes(-2);
        var trace = new InstallerTraceEvidence(new(123, start, "fictional setup"), start.AddSeconds(1));
        trace.FileBegin(1, 123, start.AddSeconds(2), @"D:\Fictional\data", true);
        trace.FileEnd(1, start.AddSeconds(3), 0, 2);
        trace.ProcessStop(123, start.AddSeconds(4));
        var report = trace.Snapshot("Stopped");
        CollectionHistory.AddPassportInstallerEvidence(history, first.Id, report, true);
        var before = File.ReadAllText(history);
        var repeated = report with
        {
            SessionId = Guid.NewGuid(),
            ConsentUtc = start.AddSeconds(2),
            TraceStartedUtc = start.AddSeconds(2)
        };
        Assert.Throws<InvalidOperationException>(() =>
            CollectionHistory.AddPassportInstallerEvidence(history, second.Id, repeated, true));
        Assert.Equal(before, File.ReadAllText(history));
        Assert.Empty(CollectionHistory.ShowPassport(history, second.Id).InstallerEvidence);

        // A saved file must enforce the same uniqueness rules as the writer.
        foreach (var duplicateSession in new[] { true, false })
        {
            var document = JsonNode.Parse(before)!;
            var passports = document["Passports"]!.AsArray();
            var firstPassport = passports.Single(p => p!["Id"]!.GetValue<Guid>() == first.Id)!;
            var secondPassport = passports.Single(p => p!["Id"]!.GetValue<Guid>() == second.Id)!;
            var copied = firstPassport["InstallerEvidence"]!.AsArray().Single()!.DeepClone();
            copied["CatalogExecutable"] = Path.Combine(fixture.PathFor("apps/Two"), "Two.exe");
            copied["CatalogSha256"] = second.Sha256;
            copied.AsObject().Remove("AfterSnapshotCount");
            var copiedReport = copied["Report"]!;
            if (duplicateSession)
            {
                // Keep the session ID while changing the launch identity.
                copiedReport.AsObject().Remove("Processes");
                copiedReport["Launch"]!["ProcessId"] = 789;
                foreach (var file in copiedReport["Files"]!.AsArray())
                    file!["ProcessId"] = 789;
            }
            else
            {
                // Legacy reports have no session ID but still identify the launch.
                copiedReport.AsObject().Remove("SessionId");
                copiedReport.AsObject().Remove("Processes");
            }
            secondPassport["InstallerEvidence"]!.AsArray().Add(copied);
            var fileName = duplicateSession ? "duplicate-session.json" : "duplicate-launch.json";
            fixture.Write(fileName, Encoding.UTF8.GetBytes(document.ToJsonString()));
            Assert.Throws<InvalidDataException>(() => CollectionHistory.ListPassports(fixture.PathFor(fileName)));

            // Removing the original claim leaves a valid legacy report.
            firstPassport["InstallerEvidence"]!.AsArray().Clear();
            fixture.Write("single-" + fileName, Encoding.UTF8.GetBytes(document.ToJsonString()));
            Assert.Single(CollectionHistory.ShowPassport(fixture.PathFor("single-" + fileName), second.Id).InstallerEvidence);
        }
    }

    [Fact]
    public void SavedEvidenceMustMatchItsPassportAndVerifiedSnapshot()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/One");
        fixture.DirectoryAt("apps/Two");
        fixture.Write("apps/One/One.exe", Encoding.UTF8.GetBytes("fictional one"));
        fixture.Write("apps/Two/Two.exe", Encoding.UTF8.GetBytes("fictional two"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        CatalogStore.Initialize(catalog);
        var first = CatalogStore.Add(catalog, fixture.PathFor("apps/One"), "One.exe");
        var second = CatalogStore.Add(catalog, fixture.PathFor("apps/Two"), "Two.exe");
        CollectionHistory.Update(fixture.PathFor("apps"), history, catalog);
        var start = DateTimeOffset.UtcNow.AddMinutes(-2);
        var trace = new InstallerTraceEvidence(new(123, start, "fictional setup"), start.AddSeconds(1));
        trace.FileBegin(1, 123, start.AddSeconds(2), @"D:\Fictional\data", true);
        trace.FileEnd(1, start.AddSeconds(3), 0, 2);
        trace.ProcessStop(123, start.AddSeconds(4));
        CollectionHistory.AddPassportInstallerEvidence(history, first.Id, trace.Snapshot("Stopped"), true);
        var original = File.ReadAllText(history);

        JsonNode Document() => JsonNode.Parse(original)!;
        JsonNode Passport(JsonNode document, Guid id) =>
            document["Passports"]!.AsArray().Single(p => p!["Id"]!.GetValue<Guid>() == id)!;
        JsonNode Evidence(JsonNode document) => Passport(document, first.Id)["InstallerEvidence"]!.AsArray().Single()!;
        void Check(JsonNode document, string name, bool valid)
        {
            fixture.Write(name, Encoding.UTF8.GetBytes(document.ToJsonString()));
            if (valid)
                Assert.Single(CollectionHistory.ShowPassport(fixture.PathFor(name), first.Id).InstallerEvidence);
            else
                Assert.Throws<InvalidDataException>(() => CollectionHistory.ListPassports(fixture.PathFor(name)));
        }

        var saved = Document();
        Assert.Equal(saved["Snapshots"]!.AsArray().Count, Evidence(saved)["AfterSnapshotCount"]!.GetValue<int>());

        var moved = Document();
        var copied = Evidence(moved).DeepClone();
        Passport(moved, first.Id)["InstallerEvidence"]!.AsArray().Clear();
        Passport(moved, second.Id)["InstallerEvidence"]!.AsArray().Add(copied);
        Check(moved, "moved.json", false);

        var wrongPath = Document();
        Evidence(wrongPath)["CatalogExecutable"] = Path.Combine(fixture.PathFor("apps/Two"), "Two.exe");
        Check(wrongPath, "wrong-path.json", false);
        var wrongHash = Document();
        Evidence(wrongHash)["CatalogSha256"] = second.Sha256;
        Check(wrongHash, "wrong-hash.json", false);
        var wrongCount = Document();
        Evidence(wrongCount)["AfterSnapshotCount"] = 0;
        Check(wrongCount, "wrong-count.json", false);
        var futureCount = Document();
        Evidence(futureCount)["AfterSnapshotCount"] = futureCount["Snapshots"]!.AsArray().Count + 1;
        Check(futureCount, "future-count.json", false);
        var missingProcesses = Document();
        Assert.True(Evidence(missingProcesses)["Report"]!.AsObject().Remove("Processes"));
        Check(missingProcesses, "missing-processes.json", false);

        var legacy = Document();
        Assert.True(Evidence(legacy).AsObject().Remove("AfterSnapshotCount"));
        Check(legacy, "legacy-valid.json", true);
        Evidence(legacy)["CatalogExecutable"] = Path.Combine(fixture.PathFor("apps/Two"), "Two.exe");
        Check(legacy, "legacy-wrong-path.json", false);
        Evidence(legacy)["CatalogExecutable"] = Path.Combine(fixture.PathFor("apps/One"), "One.exe");
        Evidence(legacy)["CatalogSha256"] = second.Sha256;
        Check(legacy, "legacy-wrong-hash.json", false);

        // A later catalog choice must neither rewrite the attachment nor
        // allow a valid snapshot number to point at the wrong executable.
        fixture.Write("apps/One/Alternate.exe", Encoding.UTF8.GetBytes("fictional alternate"));
        CatalogStore.Edit(catalog, first.Id, new(Executable: "Alternate.exe"));
        CollectionHistory.Update(fixture.PathFor("apps"), history, catalog);
        var attachment = Assert.Single(CollectionHistory.ShowPassport(history, first.Id).InstallerEvidence);
        Assert.Equal(1, attachment.AfterSnapshotCount);
        Assert.Equal(first.Sha256, attachment.CatalogSha256);
        var later = JsonNode.Parse(File.ReadAllText(history))!;
        Assert.Equal(2, later["Snapshots"]!.AsArray().Count);
        Evidence(later)["AfterSnapshotCount"] = 2;
        Check(later, "wrong-snapshot.json", false);
        Evidence(later).AsObject().Remove("AfterSnapshotCount");
        Check(later, "legacy-earlier-snapshot.json", true);
    }
}
