using System;
using System.IO;
using System.Linq;
using System.Text;
using CORE.History;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IsolatedPassportTests
{
    [Fact]
    public void ConfirmedAssociationsAndDeletionAreIsolatedAcrossRescans()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.DirectoryAt("apps/InkPadCopy");
        fixture.DirectoryAt("saves");
        var image = Encoding.UTF8.GetBytes("fictional editor");
        fixture.Write("apps/InkPad/InkPad.exe", image);
        fixture.Write("apps/InkPadCopy/InkPad.exe", image);
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var apps = fixture.PathFor("apps");
        CatalogStore.Initialize(catalog);
        var first = CatalogStore.Add(catalog, fixture.PathFor("apps/InkPad"), "InkPad.exe");
        var second = CatalogStore.Add(catalog, fixture.PathFor("apps/InkPadCopy"), "InkPad.exe");
        CatalogStore.LinkFolder(catalog, first.Id, fixture.PathFor("saves"), "Saves");
        CollectionHistory.Update(apps, history, catalog);
        var reference = fixture.PathFor("fictional-shortcut.lnk");
        var original = File.ReadAllBytes(history);
        Assert.Throws<ArgumentException>(() => CollectionHistory.AddPassportAssociation(history, first.Id,
            "Shortcut", reference, "Operator selected", false));
        Assert.Equal(original, File.ReadAllBytes(history));
        Assert.True(PassportCommands.Run(["passport", "add", history, first.Id.ToString(),
            "shortcut", reference, "Operator selected", "--confirm"]));
        Assert.True(PassportCommands.Run(["passport", "show", history, first.Id.ToString()]));
        var passport = CollectionHistory.ShowPassport(history, first.Id);
        Assert.Single(passport.Associations);
        Assert.Equal(reference, passport.Associations[0].Reference);
        Assert.Empty(CollectionHistory.ShowPassport(history, second.Id).Associations);
        CollectionHistory.Update(apps, history, catalog);
        Assert.Single(CollectionHistory.ShowPassport(history, first.Id).Associations);
        Assert.Throws<ArgumentException>(() => CollectionHistory.DeletePassport(history, first.Id, false));
        var catalogBeforeDelete = File.ReadAllBytes(catalog);
        var firstExe = fixture.PathFor("apps/InkPad/InkPad.exe");
        var secondExe = fixture.PathFor("apps/InkPadCopy/InkPad.exe");
        var firstBeforeDelete = File.ReadAllBytes(firstExe);
        var secondBeforeDelete = File.ReadAllBytes(secondExe);
        Assert.True(PassportCommands.Run(["passport", "delete", history, first.Id.ToString(), "--confirm"]));
        Assert.Equal(catalogBeforeDelete, File.ReadAllBytes(catalog));
        Assert.Equal(firstBeforeDelete, File.ReadAllBytes(firstExe));
        Assert.Equal(secondBeforeDelete, File.ReadAllBytes(secondExe));
        Assert.DoesNotContain(CollectionHistory.ListPassports(history), p => p.Id == first.Id);
        Assert.True(CollectionHistory.ShowPassport(history, second.Id).InLatestSnapshot);
        CollectionHistory.Update(apps, history, catalog);
        Assert.DoesNotContain(CollectionHistory.ListPassports(history), p => p.Id == first.Id);
        Assert.Contains(CollectionHistory.ListPassports(history), p => p.Id == second.Id);
        Assert.True(PassportCommands.Run(["passport", "list", history]));
    }

    [Fact]
    public void PassportAndExternalEvidenceSurviveAbsenceWithoutDereferencingReferences()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.DirectoryAt("holding");
        fixture.DirectoryAt("saves");
        fixture.Write("apps/InkPad/InkPad.exe", Encoding.UTF8.GetBytes("fictional editor"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var apps = fixture.PathFor("apps");
        CatalogStore.Initialize(catalog);
        var entry = CatalogStore.Add(catalog, fixture.PathFor("apps/InkPad"), "InkPad.exe");
        CatalogStore.LinkFolder(catalog, entry.Id, fixture.PathFor("saves"), "Saves");
        CollectionHistory.Update(apps, history, catalog);
        CollectionHistory.AddPassportAssociation(history, entry.Id, "Registry",
            "FictionalRegistryReference", "Operator evidence", true);
        fixture.MoveDirectory("apps/InkPad", "holding/InkPad");
        CollectionHistory.Update(apps, history, catalog);
        var passport = CollectionHistory.ShowPassport(history, entry.Id);
        Assert.False(passport.InLatestSnapshot);
        Assert.NotEmpty(passport.Observations);
        Assert.Single(passport.Associations);
        Assert.Empty(CollectionHistory.UninstallEvidence(history));
        Assert.Throws<InvalidOperationException>(() => CollectionHistory.AddPassportAssociation(history, entry.Id,
            "Shortcut", "fictional reference", "Operator evidence", true));
        CollectionHistory.RecordConfirmedUninstall(history, entry.Id.ToString("N"), DateTimeOffset.UtcNow, "operator");
        CollectionHistory.Update(apps, history, catalog);
        Assert.Equal(entry.Id.ToString("N"), CollectionHistory.UninstallEvidence(history).Single().InstallationId);
        Assert.False(CollectionHistory.ShowPassport(history, entry.Id).InLatestSnapshot);
    }
}
