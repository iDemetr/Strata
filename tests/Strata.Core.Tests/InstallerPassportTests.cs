using System.Text;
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
}
